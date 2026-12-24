namespace TripleBackend.Models;

/// <summary>
/// Something that went wrong inside the game, sent by the game itself.
///
/// The user's request, after a practice hand froze on their father's phone (3 October): the
/// opponent's decision tree found no card to play and the game sat there for good. Nobody could
/// have said why from the outside -- what explained it was the cards on the table. So a report
/// carries the board as it was, and the user reads it and decides what to do, the same way they
/// read player reports.
///
/// Reviewed by hand, like <see cref="Report"/>: <see cref="ReviewedAt"/> is the whole workflow.
/// </summary>
public class ErrorReport
{
    public Guid Id { get; set; }

    /// <summary>
    /// The account, when the player was signed in. Most of what can go wrong happens against the
    /// computer, which needs no account, so this is often empty. Set null if the account is
    /// deleted: a report is about the game, not the person.
    /// </summary>
    public Guid? UserId { get; set; }

    public User? User { get; set; }

    /// <summary>
    /// A random id the game makes once per install. What ties together several reports from one
    /// phone when there is no account, and what the per-phone limit counts.
    /// </summary>
    public string InstallId { get; set; } = "";

    /// <summary>
    /// What happened: "ai-no-move" (the computer found no card to play), "stall" (the board
    /// stopped moving and never started again), "exception" (an error the game did not catch).
    /// </summary>
    public string Kind { get; set; } = "";

    /// <summary>The game mode it happened in: Play, Practice, Training, Online, Menu...</summary>
    public string Mode { get; set; } = "";

    /// <summary>One line: the exception's message, or what the game was waiting for.</summary>
    public string Message { get; set; } = "";

    /// <summary>The stack trace, when there is one.</summary>
    public string? StackTrace { get; set; }

    /// <summary>
    /// The board as JSON: every card with its owner, the hands, the cards on the table, trump,
    /// whose turn, the flags that hold the table. "{}" outside a game.
    /// </summary>
    public string State { get; set; } = "{}";

    /// <summary>The last lines the game logged before it happened, oldest first, as plain text.</summary>
    public string? Log { get; set; }

    public string AppVersion { get; set; } = "";

    /// <summary>The phone's model and operating system, as Unity names them.</summary>
    public string Device { get; set; } = "";

    /// <summary>When the game says it happened. Can be well before <see cref="CreatedAt"/>: a
    /// report made offline is kept on the phone and sent the next time it can be.</summary>
    public DateTimeOffset? OccurredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the user looked at it. Null is "not reviewed yet". Written by hand.</summary>
    public DateTimeOffset? ReviewedAt { get; set; }
}
