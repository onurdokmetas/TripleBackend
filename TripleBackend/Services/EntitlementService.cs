using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

/// <summary>
/// What an account holds. There is only one thing left to hold — membership — and it does
/// not open any door: multiplayer, the leaderboard and friends are open to everyone signed
/// in. Membership buys the game without ads, so this answers "should this player see ads?"
/// and nothing else.
///
/// The seven-day trial was removed on 16 August, together with every gate it fed. It existed
/// to make access expire; nothing expires now, so a player who never pays is a player who
/// sees ads rather than a player who is turned away.
/// </summary>
public sealed record Entitlement(bool IsMember, DateTimeOffset? ExpiresAt)
{
    public static readonly Entitlement None = new(false, null);
}

public interface IEntitlementService
{
    Task<Entitlement> GetAsync(Guid userId, CancellationToken ct);
}

public sealed class EntitlementService(AppDbContext db) : IEntitlementService
{
    /// <summary>
    /// Grace period still counts as membership: the store is retrying the payment, and
    /// putting the ads back mid-retry is the wrong side to err on. So does a cancelled one until
    /// its end: cancelling stops the next renewal, not the month already paid for.
    /// </summary>
    private static readonly SubscriptionStatus[] GrantingStatuses =
    [
        SubscriptionStatus.Active,
        SubscriptionStatus.GracePeriod,
        SubscriptionStatus.Canceled
    ];

    public async Task<Entitlement> GetAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        // The user row is not read at all any more: with the trial gone there is nothing on
        // it that decides membership, and a subscription cannot exist without an account.
        //The account's few rows are read and the dates compared here rather than in SQL: the
        //tests run on SQLite, which cannot compare DateTimeOffset in a query, and an account has
        //one subscription row per purchase -- a handful at most.
        var rows = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.UserId == userId && s.ExpiresAt != null)
            .Select(s => new { s.Status, s.ExpiresAt })
            .ToListAsync(ct);

        var subscriptionExpiry = rows
            .Where(s => GrantingStatuses.Contains(s.Status) && s.ExpiresAt > now)
            .Max(s => s.ExpiresAt);

        return subscriptionExpiry is null
            ? Entitlement.None
            : new Entitlement(true, subscriptionExpiry);
    }
}
