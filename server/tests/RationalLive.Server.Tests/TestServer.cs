using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace RationalLive.Server.Tests;

public class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Stands in for Expo's push service.</summary>
public class FakeExpo : HttpMessageHandler
{
    public List<JsonElement> Sent { get; } = [];
    public HttpStatusCode SendStatus { get; set; } = HttpStatusCode.OK;
    /// <summary>Error code for a push token, or null to accept it.</summary>
    public Func<string, string?> SendError { get; set; } = _ => null;
    public Dictionary<string, object> Receipts { get; } = [];
    public Func<Task>? DuringSend { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
        if (request.RequestUri!.AbsoluteUri == "https://exp.host/--/api/v2/push/getReceipts")
            return Json(new { data = Receipts });

        Assert.Equal("https://exp.host/--/api/v2/push/send", request.RequestUri.AbsoluteUri);
        if (DuringSend is not null) await DuringSend();
        if (SendStatus != HttpStatusCode.OK) return new(SendStatus) { Content = new StringContent("down") };
        var results = new List<object>();
        foreach (var message in payload.EnumerateArray())
        {
            var token = message.GetProperty("to").GetString()!;
            if (SendError(token) is { } error)
                results.Add(new { status = "error", message = "no", details = new { error } });
            else
            {
                Sent.Add(message.Clone());
                results.Add(new { status = "ok", id = "ticket-" + Sent.Count });
            }
        }
        return Json(new { data = results });
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
}

public sealed class TestServer : WebApplicationFactory<Program>
{
    public const string ApiKey = "test-key-test-key-test-key-test-key";
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"rational-live-{Guid.NewGuid():N}.db");
    public TestClock Clock { get; } = new();
    public FakeExpo Expo { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Admin:ApiKey", ApiKey);
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_file}");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(Clock);
            s.AddHttpClient<ExpoPushClient>().ConfigurePrimaryHttpMessageHandler(() => Expo);
            // Tests run the dispatcher themselves.
            s.Remove(s.Single(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(PushWorker)));
        });
    }

    public HttpClient Admin()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", ApiKey);
        return client;
    }

    public async Task AddCustomer(string username, string password = "password1") =>
        (await Admin().PostAsJsonAsync("/api/admin/customers", new { username, password })).EnsureSuccessStatusCode();

    /// <summary>Logs a phone in and registers it for pushes if it has a push token.</summary>
    public async Task<HttpClient> Phone(string username, string? pushToken = null, string password = "password1")
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/login", new { username, password });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<CustomerApi.LoginResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        if (pushToken is not null)
            (await client.PutAsJsonAsync("/api/device", new { pushToken = $"ExponentPushToken[{pushToken}]" }))
                .EnsureSuccessStatusCode();
        return client;
    }

    public async Task<AdminApi.SendResponse> Send(object request)
    {
        var response = await Admin().PostAsJsonAsync("/api/admin/notifications", request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AdminApi.SendResponse>())!;
    }

    public async Task Dispatch()
    {
        using var scope = Services.CreateScope();
        while (await scope.ServiceProvider.GetRequiredService<PushDispatcher>().RunOnceAsync(default)) { }
    }

    public async Task<JsonElement> Status(int id) =>
        await Admin().GetFromJsonAsync<JsonElement>($"/api/admin/notifications/{id}");

    public async Task<int> Pushes(int id, string status) =>
        (await Status(id)).GetProperty("pushes").GetProperty(status).GetInt32();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(_file + suffix);
    }
}
