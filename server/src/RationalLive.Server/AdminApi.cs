using Microsoft.EntityFrameworkCore;

namespace RationalLive.Server;

/// <summary>What our own programs call: customer accounts and sending notifications.</summary>
public static class AdminApi
{
    public record CreateCustomer(string? Username, string? Password, string? DisplayName);
    public record UpdateCustomer(string? Password, string? DisplayName, bool? IsActive);
    public record CustomerDto(string Username, string DisplayName, bool IsActive, int Phones);
    public record SendRequest(string[]? Usernames, bool All, string? Title, string? Body, string? Reference);
    public record SendResponse(int Id, int Recipients, int Phones, string[] UnknownUsernames, bool Duplicate);

    public const int MinPassword = 8, MaxPassword = 200, MaxName = 100, MaxTitle = 150, MaxBody = 4000;

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/admin").AddEndpointFilter<AdminAuthFilter>();

        api.MapGet("/customers", async (AppDb db) => await db.Customers.OrderBy(c => c.NormalizedUsername)
            .Select(c => new CustomerDto(c.Username, c.DisplayName, c.IsActive,
                db.Sessions.Count(s => s.CustomerId == c.Id && s.PushToken != null)))
            .ToListAsync());
        api.MapPost("/customers", Create);
        api.MapPut("/customers/{username}", Update);
        api.MapPost("/notifications", Send);
        api.MapGet("/notifications/{id:int}", Status);
    }

    private static IResult Bad(string error) => Results.BadRequest(new { error });

    private static string? CheckPassword(string? password) =>
        password is null || password.Length is < MinPassword or > MaxPassword
            ? $"Password must be {MinPassword} to {MaxPassword} characters." : null;

    private static async Task<IResult> Create(CreateCustomer request, AppDb db, Passwords passwords, TimeProvider clock)
    {
        var username = request.Username?.Trim() ?? "";
        if (username.Length is 0 or > MaxName) return Bad($"Username must be 1 to {MaxName} characters.");
        if (CheckPassword(request.Password) is { } error) return Bad(error);
        var name = string.IsNullOrWhiteSpace(request.DisplayName) ? username : request.DisplayName.Trim();
        if (name.Length > MaxName) return Bad($"Display name must be at most {MaxName} characters.");

        var normalized = Customer.Normalize(username);
        if (await db.Customers.AnyAsync(c => c.NormalizedUsername == normalized))
            return Results.Conflict(new { error = "That username already exists." });

        var customer = new Customer
        {
            Username = username, NormalizedUsername = normalized, DisplayName = name,
            CreatedUtc = clock.GetUtcNow().UtcDateTime,
        };
        customer.PasswordHash = passwords.Hash(customer, request.Password!);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return Results.Json(new CustomerDto(username, name, true, 0), statusCode: 201);
    }

    private static async Task<IResult> Update(string username, UpdateCustomer request, AppDb db, Passwords passwords)
    {
        var normalized = Customer.Normalize(username);
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.NormalizedUsername == normalized);
        if (customer is null) return Results.NotFound(new { error = "No such customer." });
        if (request.Password is not null && CheckPassword(request.Password) is { } error) return Bad(error);
        if (request.DisplayName?.Trim().Length > MaxName) return Bad($"Display name must be at most {MaxName} characters.");

        if (!string.IsNullOrWhiteSpace(request.DisplayName)) customer.DisplayName = request.DisplayName.Trim();
        if (request.IsActive is { } active) customer.IsActive = active;
        if (request.Password is not null) customer.PasswordHash = passwords.Hash(customer, request.Password);

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.SaveChangesAsync();
        // A new password or a blocked account logs out every phone.
        if (request.Password is not null || request.IsActive == false)
            await db.Sessions.Where(s => s.CustomerId == customer.Id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Send(SendRequest request, AppDb db, PushSignal signal, TimeProvider clock)
    {
        var title = request.Title?.Trim() ?? "";
        var body = request.Body?.Trim() ?? "";
        if (title.Length is 0 or > MaxTitle) return Bad($"Title must be 1 to {MaxTitle} characters.");
        if (body.Length is 0 or > MaxBody) return Bad($"Body must be 1 to {MaxBody} characters.");

        var names = (request.Usernames ?? []).Where(u => !string.IsNullOrWhiteSpace(u))
            .DistinctBy(Customer.Normalize).ToArray();
        if (request.All == names.Length > 0) return Bad("Give either usernames or \"all\": true.");

        var reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim();
        if (reference?.Length > MaxName) return Bad($"Reference must be at most {MaxName} characters.");
        if (reference is not null && await FindDuplicate(db, reference) is { } earlier) return earlier;

        var normalized = names.Select(Customer.Normalize).ToArray();
        var customers = await db.Customers
            .Where(c => c.IsActive && (request.All || normalized.Contains(c.NormalizedUsername)))
            .Select(c => new { c.Id, c.NormalizedUsername }).ToListAsync();
        var found = customers.Select(c => c.NormalizedUsername).ToHashSet();
        var unknown = names.Where(n => !found.Contains(Customer.Normalize(n))).ToArray();
        if (customers.Count == 0)
            return Results.NotFound(new { error = "No active customer matches.", unknownUsernames = unknown });

        var ids = customers.Select(c => c.Id).ToArray();
        var phones = (await db.Sessions
            .Where(s => s.PushToken != null && (request.All || ids.Contains(s.CustomerId)))
            .Select(s => new { s.Id, s.CustomerId, s.PushToken }).ToListAsync()).ToLookup(s => s.CustomerId);

        var now = clock.GetUtcNow().UtcDateTime;
        var notification = new Notification { Reference = reference, Title = title, Body = body, CreatedUtc = now };
        var phoneCount = 0;
        foreach (var id in ids)
        {
            var message = new Message { CustomerId = id, Notification = notification };
            db.Messages.Add(message);
            foreach (var phone in phones[id])
            {
                db.Pushes.Add(new Push
                {
                    Message = message, SessionId = phone.Id, PushToken = phone.PushToken!, NextActionUtc = now,
                });
                phoneCount++;
            }
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException) when (reference is not null)
        {
            // The same reference may have been saved by a parallel call.
            db.ChangeTracker.Clear();
            if (await FindDuplicate(db, reference) is { } other) return other;
            throw;
        }
        signal.Set();
        return Results.Ok(new SendResponse(notification.Id, ids.Length, phoneCount, unknown, false));
    }

    private static async Task<IResult?> FindDuplicate(AppDb db, string reference)
    {
        var n = await db.Notifications.Where(n => n.Reference == reference).Select(n => new
        {
            n.Id, Recipients = n.Messages.Count, Phones = db.Pushes.Count(p => p.Message.NotificationId == n.Id),
        }).SingleOrDefaultAsync();
        return n is null ? null : Results.Ok(new SendResponse(n.Id, n.Recipients, n.Phones, [], true));
    }

    private static async Task<IResult> Status(int id, AppDb db)
    {
        var n = await db.Notifications.Where(n => n.Id == id).Select(n => new
        {
            n.Id, n.Title, n.Body, n.Reference, n.CreatedUtc,
            Recipients = n.Messages.Count, Read = n.Messages.Count(m => m.ReadUtc != null),
        }).SingleOrDefaultAsync();
        if (n is null) return Results.NotFound(new { error = "No such notification." });

        var pushes = await db.Pushes.Where(p => p.Message.NotificationId == id)
            .GroupBy(p => p.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        int Count(PushStatus s) => pushes.SingleOrDefault(p => p.Key == s)?.Count ?? 0;
        var errors = await db.Pushes.Where(p => p.Message.NotificationId == id && p.Error != null)
            .Select(p => p.Error).Distinct().Take(10).ToListAsync();
        return Results.Ok(new
        {
            n.Id, n.Title, n.Body, n.Reference, n.CreatedUtc, n.Recipients, n.Read,
            Pushes = new
            {
                Queued = Count(PushStatus.Queued), Accepted = Count(PushStatus.Accepted),
                Sent = Count(PushStatus.Sent), Failed = Count(PushStatus.Failed),
            },
            Errors = errors,
        });
    }
}
