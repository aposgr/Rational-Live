using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace RationalLive.Server;

public static class Tokens
{
    public static string Create() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Only the hash is stored, so a copy of the database cannot be used to log in.</summary>
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public class Passwords
{
    private readonly PasswordHasher<Customer> _hasher = new();
    private readonly string _dummyHash;

    public Passwords() => _dummyHash = _hasher.HashPassword(null!, Tokens.Create());

    public string Hash(Customer customer, string password) => _hasher.HashPassword(customer, password);

    /// <summary>Does the same work for an unknown customer, so timing does not reveal usernames.</summary>
    public bool Verify(Customer? customer, string password) =>
        _hasher.VerifyHashedPassword(customer!, customer?.PasswordHash ?? _dummyHash, password)
            != PasswordVerificationResult.Failed && customer is not null;
}

/// <summary>Slows down password guessing by counting failed logins, in memory.</summary>
public class LoginThrottle(TimeProvider clock)
{
    public const int MaxPerAccount = 10;
    public const int MaxPerAddress = 50;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<string, (int Count, DateTimeOffset Until)> _failures = new();

    public bool IsBlocked(string address, string username) =>
        Count(AccountKey(address, username)) >= MaxPerAccount || Count(address) >= MaxPerAddress;

    public void Failed(string address, string username)
    {
        var now = clock.GetUtcNow();
        if (_failures.Count > 10_000)
            foreach (var old in _failures.Where(f => f.Value.Until <= now))
                _failures.TryRemove(old);

        foreach (var key in new[] { AccountKey(address, username), address })
            _failures.AddOrUpdate(key, _ => (1, now + Window),
                (_, f) => f.Until <= now ? (1, now + Window) : (f.Count + 1, f.Until));
    }

    public void Succeeded(string address, string username) =>
        _failures.TryRemove(AccountKey(address, username), out _);

    private int Count(string key) =>
        _failures.TryGetValue(key, out var f) && f.Until > clock.GetUtcNow() ? f.Count : 0;

    // Hashed so that a very long username cannot fill the memory.
    private static string AccountKey(string address, string username) =>
        address + "|" + Tokens.Hash(Customer.Normalize(username));
}

/// <summary>Requires "Authorization: Bearer &lt;token&gt;" from a logged-in phone.</summary>
public class CustomerAuthFilter(AppDb db, TimeProvider clock) : IEndpointFilter
{
    public static readonly TimeSpan IdleLimit = TimeSpan.FromDays(180);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var header = ctx.HttpContext.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return Results.Unauthorized();

        var hash = Tokens.Hash(header["Bearer ".Length..].Trim());
        var now = clock.GetUtcNow().UtcDateTime;
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.TokenHash == hash && s.Customer.IsActive);
        if (session is null || now - session.LastUsedUtc > IdleLimit) return Results.Unauthorized();

        if (now - session.LastUsedUtc > TimeSpan.FromDays(1))
            await db.Sessions.Where(s => s.Id == session.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastUsedUtc, now));

        ctx.HttpContext.Items[typeof(Session)] = session;
        return await next(ctx);
    }
}

/// <summary>Requires our secret key in the X-Api-Key header.</summary>
public class AdminAuthFilter(IConfiguration config) : IEndpointFilter
{
    public const int MinKeyLength = 32;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var given = SHA256.HashData(Encoding.UTF8.GetBytes(ctx.HttpContext.Request.Headers["X-Api-Key"].ToString()));
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(config["Admin:ApiKey"]!));
        return CryptographicOperations.FixedTimeEquals(given, expected) ? await next(ctx) : Results.Unauthorized();
    }
}
