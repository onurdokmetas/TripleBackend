namespace TripleBackend.Models;

/// <summary>
/// One player refusing another. Directional and one row per direction, deliberately not a
/// <see cref="Friendship"/> row with a blocked status.
///
/// Friendship keeps one row per pair, because a friendship is mutual once accepted and two
/// rows would be two places for the same fact to disagree. A block is the opposite shape: it
/// is one person's decision, each side can take it separately, and each side has to be able
/// to undo their own without touching the other's. Folded into the pair row, one unblock
/// would quietly lift both.
///
/// It would also have meant reading RequesterId as "blocker", and a column that means two
/// things is how a column starts lying.
///
/// A pair is never both friends and blocked: blocking is only offered for someone who is not
/// a friend, so removing the friendship first is a deliberate step the player takes.
/// </summary>
public class Block
{
    public Guid Id { get; set; }

    /// <summary>The one who decided.</summary>
    public Guid BlockerId { get; set; }

    /// <summary>The one being refused. Never told.</summary>
    public Guid BlockedId { get; set; }

    public User? Blocker { get; set; }
    public User? Blocked { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
