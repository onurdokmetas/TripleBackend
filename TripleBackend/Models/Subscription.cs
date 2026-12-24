namespace TripleBackend.Models;

public enum StorePlatform
{
    GooglePlay = 1,
    AppStore = 2
}

/// <summary>
/// Mirrors the states both stores can report. Grace period still grants access
/// (the store is retrying payment); on hold and paused do not.
/// </summary>
public enum SubscriptionStatus
{
    Unknown = 0,
    Active = 1,
    GracePeriod = 2,
    OnHold = 3,
    Paused = 4,
    Canceled = 5,
    Expired = 6,
    Refunded = 7
}

public class Subscription
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User? User { get; set; }

    public StorePlatform Platform { get; set; }

    public required string ProductId { get; set; }

    /// <summary>
    /// The identifier that stays constant across renewals: Apple's
    /// originalTransactionId, or the Play subscription's purchase token lineage.
    /// Renewal notifications are matched back to a row through this.
    /// </summary>
    public required string OriginalTransactionId { get; set; }

    /// <summary>
    /// Latest token handed to us by the client, used when re-querying the store API.
    /// Rotates on renewal for Google Play, so it is kept separate from the id above.
    /// </summary>
    public string? PurchaseToken { get; set; }

    public SubscriptionStatus Status { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public bool AutoRenewing { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
