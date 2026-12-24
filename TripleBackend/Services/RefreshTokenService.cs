using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

/// <summary>The raw token and when it dies. The raw value is returned once and never stored.</summary>
public sealed record IssuedRefreshToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Why a redemption failed. The client is told nothing more than "sign in again", but the
/// server needs the distinction: <see cref="Reused"/> is the one that means a token was
/// presented after it had already been spent, which is the fingerprint of a stolen copy.
/// </summary>
public enum RefreshFailure
{
    Unknown,
    Expired,
    Revoked,
    Reused
}

public sealed record RefreshResult(User? User, IssuedRefreshToken? Token, RefreshFailure? Failure)
{
    public bool Succeeded => User is not null && Token is not null;
}

public interface IRefreshTokenService
{
    Task<IssuedRefreshToken> IssueAsync(User user, CancellationToken ct);

    Task<RefreshResult> RedeemAsync(string rawToken, CancellationToken ct);

    /// <summary>Signing out: the presented token and everything it was rotated from or into.</summary>
    Task<bool> RevokeAsync(string rawToken, CancellationToken ct);
}

public sealed class RefreshTokenService(
    AppDbContext db,
    IOptions<Options.JwtOptions> options,
    ILogger<RefreshTokenService> logger) : IRefreshTokenService
{
    private readonly Options.JwtOptions _options = options.Value;

    /// <summary>
    /// 32 bytes of cryptographic randomness, base64url encoded. Not a JWT and deliberately not
    /// readable: it carries no claims, so nothing about it can be trusted or acted on without
    /// the row it points at.
    /// </summary>
    private const int TokenBytes = 32;

    public async Task<IssuedRefreshToken> IssueAsync(User user, CancellationToken ct)
    {
        var (_, issued) = Create(user.Id, familyId: null);
        await db.SaveChangesAsync(ct);
        return issued;
    }

    public async Task<RefreshResult> RedeemAsync(string rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return new RefreshResult(null, null, RefreshFailure.Unknown);

        var now = DateTimeOffset.UtcNow;
        string hash = Hash(rawToken);

        var existing = await db.RefreshTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (existing is null)
            return new RefreshResult(null, null, RefreshFailure.Unknown);

        // A token that was already rotated is being presented a second time. The legitimate
        // client cannot do this -- it threw its copy away when it got the replacement -- so
        // either a copy leaked or one was replayed. Either way the whole chain goes, which
        // signs out whoever holds any link of it, the real player included: better a sign-in
        // than a session someone else is sharing.
        if (existing.ReplacedBy is not null)
        {
            int killed = await RevokeFamilyAsync(existing.FamilyId, now, ct);
            logger.LogWarning(
                "Refresh token reuse for user {UserId}: family {FamilyId} revoked ({Count} tokens)",
                existing.UserId, existing.FamilyId, killed);

            return new RefreshResult(null, null, RefreshFailure.Reused);
        }

        if (existing.RevokedAt is not null)
            return new RefreshResult(null, null, RefreshFailure.Revoked);

        if (existing.ExpiresAt <= now)
            return new RefreshResult(null, null, RefreshFailure.Expired);

        if (existing.User is null)
        {
            // The account went away with the token still live. Nothing to sign in as.
            logger.LogWarning("Refresh token {TokenId} has no user", existing.Id);
            return new RefreshResult(null, null, RefreshFailure.Unknown);
        }

        // The replacement's row and the spending of this one are saved together, so there is no
        // moment where the old token is dead and the new one does not exist yet.
        var (row, issued) = Create(existing.UserId, existing.FamilyId);

        existing.RevokedAt = now;
        existing.ReplacedBy = row.Id;

        await db.SaveChangesAsync(ct);

        return new RefreshResult(existing.User, issued, null);
    }

    public async Task<bool> RevokeAsync(string rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return false;

        string hash = Hash(rawToken);
        var existing = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (existing is null) return false;

        // The family, not just this link: signing out on a device should not leave the token it
        // was rotated from usable by anything that kept a copy.
        await RevokeFamilyAsync(existing.FamilyId, DateTimeOffset.UtcNow, ct);
        return true;
    }

    /// <summary>
    /// Adds a token row for the user. Tracked but not saved: the caller decides when, so a
    /// rotation writes the new token and the spending of the old one in the same transaction.
    /// </summary>
    private (RefreshToken Row, IssuedRefreshToken Issued) Create(Guid userId, Guid? familyId)
    {
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddDays(_options.RefreshLifetimeDays);

        string raw = Base64Url(RandomNumberGenerator.GetBytes(TokenBytes));
        var id = Guid.NewGuid();

        var row = new RefreshToken
        {
            Id = id,
            UserId = userId,
            TokenHash = Hash(raw),
            CreatedAt = now,
            ExpiresAt = expiresAt,
            FamilyId = familyId ?? id
        };

        db.RefreshTokens.Add(row);

        return (row, new IssuedRefreshToken(raw, expiresAt));
    }

    /// <summary>
    /// Runs as one UPDATE rather than loading the rows. Executes immediately, so callers that
    /// have nothing else pending do not need to save afterwards.
    /// </summary>
    private async Task<int> RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken ct)
    {
        int updated = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RevokedAt, now), ct);

        // ExecuteUpdate writes straight to the database and tells the change tracker nothing,
        // so a row of this family already loaded here would go on reading as live -- and a
        // redemption asked of this same context afterwards would accept a token the database
        // has just closed. Nothing in a single request does that today, because a request gets
        // its own context and both paths that call this return immediately. That is exactly why
        // it is worth closing rather than relying on: a service whose answer depends on which
        // rows happen to be loaded is a trap for whoever next calls it twice.
        //
        // Reloaded rather than assigned. Assigning the field and then marking the property
        // unmodified looks tidier and is wrong: IsModified = false puts the original value back,
        // so it undoes the assignment it is meant to tidy up -- the tests caught exactly that.
        // A reload cannot disagree with the database because it reads it.
        foreach (var entry in db.ChangeTracker.Entries<RefreshToken>().ToList())
        {
            if (entry.Entity.FamilyId != familyId) continue;

            // An Added row has nothing to reload; reloading one would detach it.
            if (entry.State is EntityState.Added or EntityState.Detached) continue;

            await entry.ReloadAsync(ct);
        }

        return updated;
    }

    public static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
