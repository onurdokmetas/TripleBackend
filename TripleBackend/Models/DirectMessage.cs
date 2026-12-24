namespace TripleBackend.Models;

/// <summary>
/// A message from one friend to another, outside a match.
///
/// Stored, unlike chat in a match, and that is the whole difference between the two: a message
/// left for somebody who is not there has to wait somewhere. Kept small on purpose -- the last
/// hundred of a conversation and none older than thirty days (the user's numbers), and a
/// conversation is deleted outright when the two stop being friends.
/// </summary>
public class DirectMessage
{
    public Guid Id { get; set; }

    public Guid SenderId { get; set; }
    public Guid RecipientId { get; set; }

    public User? Sender { get; set; }
    public User? Recipient { get; set; }

    /// <summary>Cut and flattened exactly as a line of match chat is.</summary>
    public string Text { get; set; } = "";

    /// <summary>
    /// UTC. A DateTime rather than the DateTimeOffset the other tables use, and only for the
    /// tests: this table is read ordered and bounded by time, and SQLite -- which the tests run
    /// on -- cannot order or compare DateTimeOffset. PostgreSQL stores both the same way
    /// (timestamp with time zone), so the live column is no different.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the recipient opened the conversation with it in, UTC. Null is unread.</summary>
    public DateTime? ReadAt { get; set; }
}
