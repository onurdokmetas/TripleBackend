namespace TripleBackend.Models;

public enum FriendshipStatus
{
    /// <summary>Asked for, not answered.</summary>
    Pending,

    /// <summary>Both sides are friends. One row covers the pair.</summary>
    Accepted,

    /// <summary>The addressee wants no further requests from the requester.</summary>
    Blocked
}

/// <summary>
/// One friendship, or one attempt at making one. A single row covers the pair rather than one
/// per direction: friendship is mutual once accepted, and two rows would be two places for the
/// same fact to disagree.
///
/// Direction still matters while it is pending — only the addressee can accept — so who asked
/// is kept even after it turns into a friendship.
/// </summary>
public class Friendship
{
    public Guid Id { get; set; }

    public Guid RequesterId { get; set; }
    public Guid AddresseeId { get; set; }

    public User? Requester { get; set; }
    public User? Addressee { get; set; }

    public FriendshipStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When it was accepted or blocked; null while pending.</summary>
    public DateTimeOffset? RespondedAt { get; set; }
}
