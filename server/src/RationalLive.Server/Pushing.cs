using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace RationalLive.Server;

/// <summary>Result for one push. Error is null on success; Id is the ticket to ask about later.</summary>
public record PushResult(string? Id, string? Error, string? Message);

/// <summary>Talks to Expo's push service, which passes notifications on to Apple and Google.</summary>
public class ExpoPushClient(HttpClient http)
{
    public const int MaxBatch = 100;

    public async Task<List<PushResult>> SendAsync(IEnumerable<object> messages, CancellationToken ct)
    {
        var data = await PostAsync("send", messages, ct);
        return data.EnumerateArray().Select(Parse).ToList();
    }

    /// <summary>Outcomes by ticket id. Tickets without an outcome yet are missing from the result.</summary>
    public async Task<Dictionary<string, PushResult>> GetReceiptsAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var data = await PostAsync("getReceipts", new { ids }, ct);
        // An empty result may come as [] in place of {}.
        return data.ValueKind == JsonValueKind.Object
            ? data.EnumerateObject().ToDictionary(p => p.Name, p => Parse(p.Value)) : [];
    }

    private async Task<JsonElement> PostAsync(string path, object payload, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(path, payload, ct);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Expo answered {(int)response.StatusCode}: {text[..Math.Min(text.Length, 500)]}");
        }
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return json.TryGetProperty("data", out var data) ? data : throw new JsonException("Expo's answer has no data.");
    }

    private static PushResult Parse(JsonElement e)
    {
        string? Text(JsonElement parent, string name) =>
            parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var v) ? v.GetString() : null;
        if (Text(e, "status") == "ok") return new(Text(e, "id"), null, null);
        var code = e.TryGetProperty("details", out var details) ? Text(details, "error") : null;
        return new(null, code ?? "Unknown", Text(e, "message"));
    }
}

/// <summary>Sends queued pushes and collects their outcomes. The queue is in the database, so it survives restarts.</summary>
public class PushDispatcher(AppDb db, ExpoPushClient expo, TimeProvider clock, ILogger<PushDispatcher> log)
{
    public const int MaxAttempts = 10;
    private const int MaxPushBody = 800; // Apple and Google allow about 4 KB in all; the app shows the full text.
    private static readonly TimeSpan ReceiptDelay = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ReceiptLifetime = TimeSpan.FromHours(24);

    /// <summary>Handles one batch of each kind. Returns true if there may be more to do right away.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var sent = await SendBatchAsync(ct);
        db.ChangeTracker.Clear();
        var checkedReceipts = await CheckReceiptsAsync(ct);
        return sent || checkedReceipts;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private Task<List<Push>> DueAsync(PushStatus status, CancellationToken ct)
    {
        var now = Now;
        return db.Pushes.Include(p => p.Message.Notification)
            .Where(p => p.Status == status && p.NextActionUtc <= now)
            .OrderBy(p => p.NextActionUtc).ThenBy(p => p.Id).Take(ExpoPushClient.MaxBatch).ToListAsync(ct);
    }

    private async Task<bool> SendBatchAsync(CancellationToken ct)
    {
        var batch = await DueAsync(PushStatus.Queued, ct);
        if (batch.Count == 0) return false;

        List<PushResult> results;
        try
        {
            results = await expo.SendAsync(batch.Select(p => (object)new
            {
                to = p.PushToken,
                title = p.Message.Notification.Title,
                body = Shorten(p.Message.Notification.Body),
                sound = "default",
                priority = "high",
                channelId = "default",
                data = new { messageId = p.MessageId },
            }), ct);
            if (results.Count != batch.Count) throw new JsonException("Expo's answer does not match the batch.");
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or JsonException or OperationCanceledException)
        {
            log.LogError("Could not send {Count} pushes, will retry: {Error}", batch.Count, e.Message);
            foreach (var push in batch) RetryLater(push, e.Message);
            await SaveAsync(ct);
            return false;
        }

        foreach (var (push, result) in batch.Zip(results))
        {
            if (result.Error is null)
            {
                push.Status = PushStatus.Accepted;
                push.TicketId = result.Id;
                push.Error = null;
                push.NextActionUtc = Now + ReceiptDelay;
            }
            else if (result.Error == "MessageRateExceeded") RetryLater(push, result.Error);
            else await FailAsync(push, result, ct);
        }
        await SaveAsync(ct);
        return true;
    }

    private async Task<bool> CheckReceiptsAsync(CancellationToken ct)
    {
        var batch = await DueAsync(PushStatus.Accepted, ct);
        if (batch.Count == 0) return false;

        Dictionary<string, PushResult> receipts;
        try
        {
            receipts = await expo.GetReceiptsAsync(batch.Where(p => p.TicketId != null).Select(p => p.TicketId!), ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or JsonException or OperationCanceledException)
        {
            log.LogWarning("Could not get push receipts: {Error}", e.Message);
            receipts = [];
        }

        foreach (var push in batch)
        {
            if (push.TicketId is not null && receipts.TryGetValue(push.TicketId, out var receipt))
            {
                if (receipt.Error is null) push.Status = PushStatus.Sent;
                else await FailAsync(push, receipt, ct);
            }
            else if (Now - push.Message.Notification.CreatedUtc > ReceiptLifetime)
            {
                push.Status = PushStatus.Failed;
                push.Error = "No receipt from Expo.";
            }
            else push.NextActionUtc = Now + ReceiptDelay;
        }
        await SaveAsync(ct);
        return true;
    }

    private void RetryLater(Push push, string error)
    {
        push.Attempts++;
        push.Error = error;
        if (push.Attempts >= MaxAttempts) push.Status = PushStatus.Failed;
        else push.NextActionUtc = Now + TimeSpan.FromSeconds(Math.Min(3600, 10 * Math.Pow(2, push.Attempts - 1)));
    }

    private async Task FailAsync(Push push, PushResult result, CancellationToken ct)
    {
        push.Status = PushStatus.Failed;
        push.Error = result.Message is null ? result.Error : $"{result.Error}: {result.Message}";
        if (result.Error == "DeviceNotRegistered")
            // App removed or notifications turned off. The app registers again when it can.
            await db.Sessions.Where(s => s.Id == push.SessionId && s.PushToken == push.PushToken)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.PushToken, (string?)null), ct);
        else
            log.LogError("Push {Id} failed: {Error}", push.Id, push.Error);
    }

    /// <summary>Saves the batch, skipping pushes that a logout deleted in the meantime.</summary>
    private async Task SaveAsync(CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException e)
            {
                foreach (var entry in e.Entries) entry.State = EntityState.Detached;
            }
        }
    }

    private static string Shorten(string text)
    {
        if (text.Length <= MaxPushBody) return text;
        var end = char.IsHighSurrogate(text[MaxPushBody - 1]) ? MaxPushBody - 1 : MaxPushBody;
        return text[..end] + "…";
    }
}

/// <summary>Wakes the push worker as soon as something is queued.</summary>
public class PushSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Set()
    {
        try { _signal.Release(); }
        catch (SemaphoreFullException) { } // Already due to wake.
    }

    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}

public class PushWorker(IServiceScopeFactory scopes, PushSignal signal, ILogger<PushWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var more = false;
            try
            {
                using var scope = scopes.CreateScope();
                more = await scope.ServiceProvider.GetRequiredService<PushDispatcher>().RunOnceAsync(ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogError(e, "Push worker failed, will try again");
            }
            if (!more) await signal.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
    }
}
