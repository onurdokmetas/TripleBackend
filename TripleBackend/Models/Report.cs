namespace TripleBackend.Models;

/// <summary>
/// One player reporting another.
///
/// The only place chat ever reaches the database. Messages are carried and forgotten; the last
/// few between a pair are held in memory for a while (ChatMemory), and they are written here
/// only when one of the two reports the other -- because a report cannot be judged without
/// what was said, and nothing else can justify keeping it.
///
/// Reviewed by hand, straight from the table, for now. <see cref="ReviewedAt"/> is the whole of
/// the workflow: the user reads a report, decides whether to do anything about it, and asks for
/// it to be marked.
/// </summary>
public class Report
{
    public Guid Id { get; set; }

    public Guid ReporterId { get; set; }
    public Guid ReportedId { get; set; }

    public User? Reporter { get; set; }
    public User? Reported { get; set; }

    /// <summary>
    /// The names at the moment of the report. The ids are what the report is about, but a name
    /// is what the reported player was showing -- and it can be changed afterwards, which is
    /// exactly what someone reported for their name would do.
    /// </summary>
    public string? ReporterUsername { get; set; }
    public string? ReportedUsername { get; set; }

    /// <summary>Where it was made from: "match", "end" (the end-of-match screen) or "profile".</summary>
    public string Source { get; set; } = "";

    /// <summary>The series being played, when the report came from a match or its end screen.</summary>
    public Guid? SeriesId { get; set; }

    /// <summary>
    /// The recent messages between the two, as a JSON array of { from, text, at } with from
    /// "reporter" or "reported". "[]" when there was nothing to keep -- a report from a profile
    /// long after the match, or a pair that never talked.
    /// </summary>
    public string Chat { get; set; } = "[]";

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// When the user looked at it and made their decision. Null is "not reviewed yet", which is
    /// what the list of new reports is. A time rather than a flag: it says as much as a flag
    /// does, and also when -- which is what "the ones I reviewed on Friday" needs.
    ///
    /// Written by hand from the database when the user asks, not by the game.
    /// </summary>
    public DateTimeOffset? ReviewedAt { get; set; }
}
