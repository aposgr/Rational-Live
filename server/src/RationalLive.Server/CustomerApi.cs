using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace RationalLive.Server;

/// <summary>What the phone app calls.</summary>
public static partial class CustomerApi
{
    public record LoginRequest(string? Username, string? Password);
    public record LoginResponse(string Token, string Username, string DisplayName);
    public record DeviceRequest(string? PushToken);
    public record MessageDto(int Id, string Title, string Body, DateTime SentUtc, bool Read);

    private const int PageSize = 50;

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/login", Login);

        var api = app.MapGroup("/api").AddEndpointFilter<CustomerAuthFilter>();
        api.MapPost("/logout", async (HttpContext http, AppDb db) =>
        {
            var id = Current(http).Id;
            await db.Sessions.Where(s => s.Id == id).ExecuteDeleteAsync();
            return Results.NoContent();
        });
        api.MapPut("/device", RegisterDevice);
        api.MapGet("/messages", async (int? before, HttpContext http, AppDb db) =>
        {
            var customerId = Current(http).CustomerId;
            return await Select(db.Messages
                .Where(m => m.CustomerId == customerId && (before == null || m.Id < before))
                .OrderByDescending(m => m.Id).Take(PageSize)).ToListAsync();
        });
        api.MapGet("/messages/{id:int}", async (int id, HttpContext http, AppDb db) =>
        {
            var customerId = Current(http).CustomerId;
            var message = await Select(db.Messages.Where(m => m.Id == id && m.CustomerId == customerId))
                .SingleOrDefaultAsync();
            return message is null ? Results.NotFound() : Results.Ok(message);
        });
        api.MapPost("/messages/{id:int}/read", async (int id, HttpContext http, AppDb db, TimeProvider clock) =>
        {
            var customerId = Current(http).CustomerId;
            var now = clock.GetUtcNow().UtcDateTime;
            await db.Messages.Where(m => m.Id == id && m.CustomerId == customerId && m.ReadUtc == null)
                .ExecuteUpdateAsync(u => u.SetProperty(m => m.ReadUtc, now));
            return Results.NoContent();
        });
    }

    private static Session Current(HttpContext http) => (Session)http.Items[typeof(Session)]!;

    private static IQueryable<MessageDto> Select(IQueryable<Message> messages) => messages.Select(m =>
        new MessageDto(m.Id, m.Notification.Title, m.Notification.Body, m.Notification.CreatedUtc, m.ReadUtc != null));

    private static async Task<IResult> Login(
        LoginRequest request, HttpContext http, AppDb db, Passwords passwords, LoginThrottle throttle, TimeProvider clock)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrEmpty(request.Password))
            return Results.BadRequest(new { error = "Username and password are required." });

        var address = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (throttle.IsBlocked(address, request.Username))
            return Results.Json(new { error = "Too many failed attempts. Try again in 15 minutes." }, statusCode: 429);

        var normalized = Customer.Normalize(request.Username);
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.NormalizedUsername == normalized);
        if (!passwords.Verify(customer, request.Password) || !customer!.IsActive)
        {
            throttle.Failed(address, request.Username);
            return Results.Json(new { error = "Wrong username or password." }, statusCode: 401);
        }
        throttle.Succeeded(address, request.Username);

        var now = clock.GetUtcNow().UtcDateTime;
        var token = Tokens.Create();
        db.Sessions.Add(new Session
        {
            CustomerId = customer.Id, TokenHash = Tokens.Hash(token), CreatedUtc = now, LastUsedUtc = now,
        });
        await db.SaveChangesAsync();
        return Results.Ok(new LoginResponse(token, customer.Username, customer.DisplayName));
    }

    private static async Task<IResult> RegisterDevice(DeviceRequest request, HttpContext http, AppDb db)
    {
        // One malformed token makes Expo reject the whole batch it is sent in.
        if (request.PushToken is null || !ExpoToken().IsMatch(request.PushToken))
            return Results.BadRequest(new { error = "pushToken is not an Expo push token." });

        // The phone may still be registered to a previous login; it now belongs to this one only.
        var id = Current(http).Id;
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Sessions.Where(s => s.PushToken == request.PushToken && s.Id != id)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.PushToken, (string?)null));
        await db.Sessions.Where(s => s.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.PushToken, request.PushToken));
        await tx.CommitAsync();
        return Results.NoContent();
    }

    [GeneratedRegex(@"\A(Exponent|Expo)PushToken\[[A-Za-z0-9_-]{1,100}\]\z")]
    private static partial Regex ExpoToken();
}
