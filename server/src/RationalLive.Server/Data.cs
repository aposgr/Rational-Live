using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace RationalLive.Server;

public class Customer
{
    public int Id { get; set; }
    public required string Username { get; set; }
    /// <summary>Upper-cased username, so that logins ignore case.</summary>
    public required string NormalizedUsername { get; set; }
    public required string DisplayName { get; set; }
    public string PasswordHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedUtc { get; set; }

    public static string Normalize(string username) => username.Trim().ToUpperInvariant();
}

/// <summary>One logged-in phone. Deleting it logs the phone out and drops its pending pushes.</summary>
public class Session
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public required string TokenHash { get; set; }
    public string? PushToken { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime LastUsedUtc { get; set; }
}

/// <summary>One send request from us, to any number of customers.</summary>
public class Notification
{
    public int Id { get; set; }
    /// <summary>Optional caller-chosen id. Repeating it does not send the notification again.</summary>
    public string? Reference { get; set; }
    public required string Title { get; set; }
    public required string Body { get; set; }
    public DateTime CreatedUtc { get; set; }
    public List<Message> Messages { get; set; } = [];
}

/// <summary>A notification in one customer's message list.</summary>
public class Message
{
    public int Id { get; set; }
    public int NotificationId { get; set; }
    public Notification Notification { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public DateTime? ReadUtc { get; set; }
}

public enum PushStatus
{
    /// <summary>Waiting to be handed to Expo.</summary>
    Queued = 0,
    /// <summary>Accepted by Expo; outcome from Apple/Google not known yet.</summary>
    Accepted = 1,
    /// <summary>Accepted by Apple/Google.</summary>
    Sent = 2,
    Failed = 3,
}

/// <summary>A push of one message to one phone.</summary>
public class Push
{
    public int Id { get; set; }
    public int MessageId { get; set; }
    public Message Message { get; set; } = null!;
    public int SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public required string PushToken { get; set; }
    public PushStatus Status { get; set; }
    public int Attempts { get; set; }
    /// <summary>When to send (Queued) or ask for the outcome (Accepted).</summary>
    public DateTime NextActionUtc { get; set; }
    public string? TicketId { get; set; }
    public string? Error { get; set; }
}

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Push> Pushes => Set<Push>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Customer>().HasIndex(c => c.NormalizedUsername).IsUnique();
        b.Entity<Session>().HasIndex(s => s.TokenHash).IsUnique();
        b.Entity<Session>().HasIndex(s => s.PushToken).IsUnique();
        b.Entity<Notification>().HasIndex(n => n.Reference).IsUnique();
        b.Entity<Message>().HasIndex(m => new { m.CustomerId, m.Id });
        b.Entity<Push>().HasIndex(p => new { p.Status, p.NextActionUtc });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder b) =>
        b.Properties<DateTime>().HaveConversion<UtcConverter>();

    /// <summary>SQLite forgets that times are UTC; without this the phone would read them as local.</summary>
    private class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
