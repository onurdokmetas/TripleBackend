namespace TripleBackend.Models;

/// <summary>
/// A long-lived credential that buys a new access token without the player signing in again.
///
/// The raw token is never stored. Only its SHA-256 hash is, for the same reason a password is
/// hashed: a copy of this table must not be usable as a set of live sessions. The raw value
/// exists exactly once, in the response that issued it.
///
/// Rotation rather than reuse. Every redemption spends the token and issues a fresh one, so a
/// value that leaks is only worth anything until the real client next refreshes — after that
/// the leaked copy is a token that has already been spent, and presenting it is the signal
/// something is wrong. That is what <see cref="ReplacedBy"/> is for: it makes a spent token
/// distinguishable from an unknown one, which is what lets reuse be detected instead of merely
/// refused.
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User? User { get; set; }

    /// <summary>SHA-256 of the raw token, hex encoded. The lookup key.</summary>
    public required string TokenHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// When the token was spent or withdrawn. Set by a normal rotation, by signing out, and by
    /// the sweep that puts a whole family out of use after a spent token is presented again.
    /// </summary>
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>
    /// The token this one was rotated into, so a chain can be walked forwards from any link.
    /// Null while the token is still the current one, or when it was revoked without a
    /// replacement.
    /// </summary>
    public Guid? ReplacedBy { get; set; }

    /// <summary>
    /// The first token of the chain: the one handed out at sign-in. Every rotation carries it
    /// forward unchanged, which is what makes "revoke the whole family" a single statement
    /// rather than a walk.
    /// </summary>
    public Guid FamilyId { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}
