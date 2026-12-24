using System.Security.Cryptography;
using System.Text;
using Google.Apis.AndroidPublisher.v3.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TripleBackend.Data;
using TripleBackend.Models;
using TripleBackend.Options;
using Subscription = TripleBackend.Models.Subscription;

namespace TripleBackend.Services;

public enum PurchaseError
{
    None,
    /// <summary>No service account yet: the server cannot check, so it does not believe.</summary>
    NotConfigured,
    /// <summary>Google does not know the token, or it is for some other product.</summary>
    Invalid,
    /// <summary>
    /// Bought while signed in to a different game account. The purchase stays with the account
    /// that bought it, the way a store purchase stays with the Google account that paid.
    /// </summary>
    OtherAccount
}

public sealed record PurchaseResult(PurchaseError Error, Entitlement Entitlement);

/// <summary>What became of a real-time notification from Google Play.</summary>
public enum NotificationOutcome
{
    /// <summary>The subscription's row was brought up to what Google says now.</summary>
    Updated,
    /// <summary>
    /// Google knows the token but no row has it yet: the phone has not sent it. It does at the
    /// next launch, and that is where the purchase is tied to an account; a notification alone
    /// cannot say whose it is.
    /// </summary>
    NotRecorded,
    /// <summary>Google does not know the token, or it is for some other product or account.</summary>
    Invalid,
    NotConfigured
}

public interface IPurchaseService
{
    /// <summary>
    /// A purchase token from the phone: asked of Google, recorded, acknowledged. Sent after a
    /// purchase and at every launch for what the phone's Play account owns, which is also how
    /// renewals and a purchase made on another phone reach the server.
    /// </summary>
    Task<PurchaseResult> VerifyGoogleAsync(Guid userId, string purchaseToken, CancellationToken ct);

    /// <summary>
    /// Asks Google again about this account's subscriptions that have not been checked for a
    /// while and are near or past their end: a renewal moves the end forward, a cancellation or
    /// a refund takes membership away. Quiet on failure -- the row as it stands still decides.
    /// </summary>
    Task RefreshStaleAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// A real-time developer notification named this token: Google is asked about it again and
    /// the row that has it is updated -- a renewal, a cancellation, a refund, a lapse -- without
    /// waiting for the player to open the game. The notification itself is only a nudge; what
    /// Google answers is what is written. Throws when Google cannot be reached, so the caller can
    /// have the notification sent again.
    /// </summary>
    Task<NotificationOutcome> ApplyGoogleNotificationAsync(string purchaseToken, CancellationToken ct);
}

public sealed class PurchaseService(
    AppDbContext db,
    IGooglePlayClient play,
    IOptions<GooglePlayOptions> options,
    ILogger<PurchaseService> logger,
    IEntitlementService entitlements) : IPurchaseService
{
    private GooglePlayOptions Options => options.Value;

    /// <summary>
    /// What the phone passes to Google as the purchase's account id, and what the server expects
    /// back. A hash rather than the id itself: Google asks for an obfuscated value, and the same
    /// function on both sides is all the binding needs. 64 hex characters, Google's limit.
    /// </summary>
    public static string AccountTag(Guid userId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("triple-member:" + userId.ToString("D"))));

    /// <summary>
    /// The key a subscription is kept under across renewals. Google hands a new token when a
    /// subscription is replaced and links it to the old one; the first token of the chain names
    /// the row. Hashed because tokens can be longer than the column.
    /// </summary>
    public static string TokenKey(string purchaseToken) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(purchaseToken)));

    public static SubscriptionStatus MapState(string? state) => state switch
    {
        "SUBSCRIPTION_STATE_ACTIVE" => SubscriptionStatus.Active,
        "SUBSCRIPTION_STATE_IN_GRACE_PERIOD" => SubscriptionStatus.GracePeriod,
        "SUBSCRIPTION_STATE_ON_HOLD" => SubscriptionStatus.OnHold,
        "SUBSCRIPTION_STATE_PAUSED" => SubscriptionStatus.Paused,
        // Cancelled means it will not renew. What was paid for still runs to its end, and
        // EntitlementService counts it until then.
        "SUBSCRIPTION_STATE_CANCELED" => SubscriptionStatus.Canceled,
        "SUBSCRIPTION_STATE_EXPIRED" => SubscriptionStatus.Expired,
        "SUBSCRIPTION_STATE_PENDING_PURCHASE_CANCELED" => SubscriptionStatus.Expired,
        _ => SubscriptionStatus.Unknown
    };

    public async Task<PurchaseResult> VerifyGoogleAsync(Guid userId, string purchaseToken, CancellationToken ct)
    {
        if (!play.IsConfigured)
            return new PurchaseResult(PurchaseError.NotConfigured, await entitlements.GetAsync(userId, ct));

        if (string.IsNullOrWhiteSpace(purchaseToken) || purchaseToken.Length > 4096)
            return new PurchaseResult(PurchaseError.Invalid, await entitlements.GetAsync(userId, ct));

        var purchase = await play.GetSubscriptionAsync(purchaseToken, ct);
        var error = Check(purchase, userId);

        if (error != PurchaseError.None)
        {
            logger.LogWarning("Purchase from {User} refused: {Error}", userId, error);
            return new PurchaseResult(error, await entitlements.GetAsync(userId, ct));
        }

        var row = await FindRowAsync(purchaseToken, purchase!.LinkedPurchaseToken, ct);

        // One store subscription, one game account: a token already recorded for someone else is
        // not handed over, whatever the account tag says.
        if (row is not null && row.UserId != userId)
        {
            logger.LogWarning("Purchase from {User} belongs to {Owner}", userId, row.UserId);
            return new PurchaseResult(PurchaseError.OtherAccount, await entitlements.GetAsync(userId, ct));
        }

        var now = DateTimeOffset.UtcNow;

        if (row is null)
        {
            row = new Subscription
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Platform = StorePlatform.GooglePlay,
                ProductId = Options.ProductId,
                OriginalTransactionId = TokenKey(purchase.LinkedPurchaseToken ?? purchaseToken),
                CreatedAt = now
            };
            db.Subscriptions.Add(row);
        }

        Apply(row, purchase, purchaseToken, now);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Subscription for {User}: {Status} until {Expires}, renewing {Renewing}, test {Test}",
            userId, row.Status, row.ExpiresAt, row.AutoRenewing, purchase.TestPurchase is not null);

        await AcknowledgeIfNeededAsync(purchase, purchaseToken, ct);

        return new PurchaseResult(PurchaseError.None, await entitlements.GetAsync(userId, ct));
    }

    public async Task RefreshStaleAsync(Guid userId, CancellationToken ct)
    {
        if (!play.IsConfigured) return;

        var now = DateTimeOffset.UtcNow;
        var checkedBefore = now.AddMinutes(-Options.RefreshAfterMinutes);

        // Near the end, or past it within the last month: those are the rows a renewal, a
        // cancellation or a refund can change. Anything older is over.
        //Filtered here rather than in SQL, as in EntitlementService: a handful of rows per account.
        var stale = (await db.Subscriptions
                .Where(s => s.UserId == userId
                            && s.Platform == StorePlatform.GooglePlay
                            && s.PurchaseToken != null
                            && s.ExpiresAt != null)
                .ToListAsync(ct))
            .Where(s => s.UpdatedAt < checkedBefore
                        && s.ExpiresAt < now.AddDays(1)
                        && s.ExpiresAt > now.AddDays(-30))
            .ToList();

        foreach (var row in stale)
        {
            try
            {
                var purchase = await play.GetSubscriptionAsync(row.PurchaseToken!, ct);

                if (purchase is null)
                {
                    row.UpdatedAt = now;
                    continue;
                }

                Apply(row, purchase, row.PurchaseToken!, now);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not refresh subscription {Id}", row.Id);
            }
        }

        if (stale.Count > 0) await db.SaveChangesAsync(ct);
    }

    public async Task<NotificationOutcome> ApplyGoogleNotificationAsync(string purchaseToken, CancellationToken ct)
    {
        if (!play.IsConfigured) return NotificationOutcome.NotConfigured;

        if (string.IsNullOrWhiteSpace(purchaseToken) || purchaseToken.Length > 4096)
            return NotificationOutcome.Invalid;

        var purchase = await play.GetSubscriptionAsync(purchaseToken, ct);
        if (purchase is null) return NotificationOutcome.Invalid;

        var row = await FindRowAsync(purchaseToken, purchase.LinkedPurchaseToken, ct);
        if (row is null) return NotificationOutcome.NotRecorded;

        // The same checks as a purchase from the phone, against the account the row belongs to.
        var error = Check(purchase, row.UserId);
        if (error != PurchaseError.None)
        {
            logger.LogWarning("Notification for subscription {Id} refused: {Error}", row.Id, error);
            return NotificationOutcome.Invalid;
        }

        Apply(row, purchase, purchaseToken, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Subscription for {User} (notification): {Status} until {Expires}, renewing {Renewing}",
            row.UserId, row.Status, row.ExpiresAt, row.AutoRenewing);

        await AcknowledgeIfNeededAsync(purchase, purchaseToken, ct);

        return NotificationOutcome.Updated;
    }

    /// <summary>The checks a purchase must pass before it is recorded. Static for the tests.</summary>
    public PurchaseError Check(SubscriptionPurchaseV2? purchase, Guid userId)
    {
        if (purchase is null) return PurchaseError.Invalid;

        if (purchase.LineItems is null || !purchase.LineItems.Any(i => i.ProductId == Options.ProductId))
            return PurchaseError.Invalid;

        // The phone sets this when it starts the purchase. A purchase without it was not made by
        // this game on behalf of an account, so it is nobody's.
        var tag = purchase.ExternalAccountIdentifiers?.ObfuscatedExternalAccountId;
        if (tag != AccountTag(userId)) return PurchaseError.OtherAccount;

        return PurchaseError.None;
    }

    private void Apply(Subscription row, SubscriptionPurchaseV2 purchase, string purchaseToken, DateTimeOffset now)
    {
        var item = purchase.LineItems?.FirstOrDefault(i => i.ProductId == Options.ProductId);

        row.PurchaseToken = purchaseToken;
        row.Status = MapState(purchase.SubscriptionState);
        row.StartedAt = purchase.StartTimeDateTimeOffset ?? row.StartedAt;
        row.ExpiresAt = item?.ExpiryTimeDateTimeOffset ?? row.ExpiresAt;
        row.AutoRenewing = item?.AutoRenewingPlan?.AutoRenewEnabled ?? false;
        row.UpdatedAt = now;
    }

    private async Task<Subscription?> FindRowAsync(string purchaseToken, string? linkedToken, CancellationToken ct)
    {
        var key = TokenKey(purchaseToken);

        var row = await db.Subscriptions.FirstOrDefaultAsync(
            s => s.Platform == StorePlatform.GooglePlay
                 && (s.OriginalTransactionId == key || s.PurchaseToken == purchaseToken), ct);

        if (row is not null || linkedToken is null) return row;

        var linkedKey = TokenKey(linkedToken);

        return await db.Subscriptions.FirstOrDefaultAsync(
            s => s.Platform == StorePlatform.GooglePlay
                 && (s.OriginalTransactionId == linkedKey || s.PurchaseToken == linkedToken), ct);
    }

    private async Task AcknowledgeIfNeededAsync(SubscriptionPurchaseV2 purchase, string purchaseToken, CancellationToken ct)
    {
        if (purchase.AcknowledgementState != "ACKNOWLEDGEMENT_STATE_PENDING") return;

        var status = MapState(purchase.SubscriptionState);
        if (status is not (SubscriptionStatus.Active or SubscriptionStatus.GracePeriod)) return;

        try
        {
            await play.AcknowledgeAsync(Options.ProductId, purchaseToken, ct);
            logger.LogInformation("Purchase acknowledged");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Recorded already, so the player is a member either way; the phone sends the token
            // again at the next launch and the acknowledgement is tried again then.
            logger.LogError(ex, "Could not acknowledge purchase");
        }
    }
}
