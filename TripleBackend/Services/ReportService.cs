using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

/// <summary>What came of trying to report someone.</summary>
public enum ReportOutcome
{
    /// <summary>Written down, and the reported player is now blocked.</summary>
    Reported,

    /// <summary>No account by that name.</summary>
    NotFound,

    /// <summary>Reporting yourself.</summary>
    Self,

    /// <summary>
    /// They are a friend. A report blocks, and a friend cannot be blocked until the friendship
    /// is removed -- the player's own rule -- so the same holds here.
    /// </summary>
    Friends
}

public interface IReportService
{
    /// <summary>
    /// Records a report and blocks the reported player. The user's decision: a player who
    /// reports someone does not want to go on talking to them, so one press does both.
    ///
    /// The recent messages between the two go with it, if there are any in ChatMemory. A second
    /// report of the same player by the same reporter within <see cref="ReportService.RepeatWindow"/>
    /// is not written again, but still blocks. The screens stop offering it in that window
    /// (<see cref="HasReportedRecentlyAsync"/>); this is the server holding the same line against
    /// a client that does not.
    /// </summary>
    Task<ReportOutcome> ReportAsync(Guid reporterId, Guid reportedId, string source, Guid? seriesId,
                                    CancellationToken ct);

    /// <summary>By name, which is the only handle the profile of a non-friend carries.</summary>
    Task<ReportOutcome> ReportByUsernameAsync(Guid reporterId, string? username, CancellationToken ct);

    /// <summary>
    /// Whether this reporter has reported this player within <see cref="ReportService.RepeatWindow"/>.
    /// The profile and the match menus read it to say "reported" instead of offering it again.
    /// </summary>
    Task<bool> HasReportedRecentlyAsync(Guid reporterId, Guid reportedId, CancellationToken ct);
}

public sealed class ReportService(
    AppDbContext db,
    IBlockService blocks,
    IChatMemory chat,
    ILogger<ReportService> logger) : IReportService
{
    /// <summary>
    /// How long one player's report of another stands before they can report them again. The
    /// user's rule, and it was ten minutes -- long enough to catch a repeated tap, not long
    /// enough to stop one player filing the same person over and over. A week: reports are for
    /// somebody to read, and a pile of copies from one reporter is noise that buries the others.
    /// </summary>
    public static readonly TimeSpan RepeatWindow = TimeSpan.FromDays(7);

    public Task<bool> HasReportedRecentlyAsync(Guid reporterId, Guid reportedId, CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow - RepeatWindow;

        return db.Reports.AnyAsync(
            r => r.ReporterId == reporterId && r.ReportedId == reportedId && r.CreatedAt > since, ct);
    }

    public async Task<ReportOutcome> ReportAsync(Guid reporterId, Guid reportedId, string source,
                                                 Guid? seriesId, CancellationToken ct)
    {
        if (reporterId == reportedId) return ReportOutcome.Self;

        bool friends = await db.Friendships.AnyAsync(
            f => f.Status == FriendshipStatus.Accepted
              && ((f.RequesterId == reporterId && f.AddresseeId == reportedId)
               || (f.RequesterId == reportedId && f.AddresseeId == reporterId)), ct);

        if (friends) return ReportOutcome.Friends;

        var now = DateTimeOffset.UtcNow;
        var since = now - RepeatWindow;

        bool repeat = await db.Reports.AnyAsync(
            r => r.ReporterId == reporterId && r.ReportedId == reportedId && r.CreatedAt > since, ct);

        if (!repeat)
        {
            var lines = chat.Recent(reporterId, reportedId);

            // Said as who, not as an id: the reader of a report wants to know which side said
            // each line, and "reporter" / "reported" answers that without a lookup.
            var json = JsonSerializer.Serialize(lines.Select(l => new
            {
                from = l.FromUserId == reporterId ? "reporter" : "reported",
                text = l.Text,
                at = l.At
            }));

            var names = await db.Users
                .Where(u => u.Id == reporterId || u.Id == reportedId)
                .Select(u => new { u.Id, u.Username })
                .ToListAsync(ct);

            var report = new Report
            {
                Id = Guid.CreateVersion7(),
                ReporterId = reporterId,
                ReportedId = reportedId,
                ReporterUsername = names.FirstOrDefault(n => n.Id == reporterId)?.Username,
                ReportedUsername = names.FirstOrDefault(n => n.Id == reportedId)?.Username,
                Source = source,
                SeriesId = seriesId,
                Chat = json,
                CreatedAt = now
            };

            db.Reports.Add(report);
            await db.SaveChangesAsync(ct);

            // The line a review starts from. Names rather than the chat itself: the messages
            // are in the table, and the journal is not a place to copy them to.
            logger.LogWarning("Report {ReportId}: {Reporter} reported {Reported} from {Source}, {Lines} messages kept",
                report.Id, report.ReporterUsername, report.ReportedUsername, source, lines.Count);
        }

        await blocks.BlockAsync(reporterId, reportedId, ct);

        return ReportOutcome.Reported;
    }

    public async Task<ReportOutcome> ReportByUsernameAsync(Guid reporterId, string? username,
                                                           CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username)) return ReportOutcome.NotFound;

        // Folded the same way the name was stored, so it can be found however it was typed.
        string normalized = Usernames.Fold(username);

        var target = await db.Users
            .Where(u => u.UsernameNormalized == normalized)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);

        if (target == Guid.Empty) return ReportOutcome.NotFound;

        return await ReportAsync(reporterId, target, "profile", null, ct);
    }
}
