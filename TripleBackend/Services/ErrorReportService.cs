using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

/// <summary>What the game sends when something went wrong. Every field is optional on the wire.</summary>
public sealed record ErrorReportInput(
    string? InstallId,
    string? Kind,
    string? Mode,
    string? Message,
    string? StackTrace,
    string? State,
    string? Log,
    string? AppVersion,
    string? Device,
    DateTimeOffset? OccurredAt);

public enum ErrorReportOutcome
{
    Stored,

    /// <summary>Over a limit. Not an error to the game: it drops the report and moves on.</summary>
    Limited,

    /// <summary>No install id or no kind -- nothing a review could place.</summary>
    Invalid
}

public interface IErrorReportService
{
    /// <summary>
    /// Writes a report down. Anyone can send one, signed in or not, since most of what goes
    /// wrong happens against the computer; so the size of every field and the number of reports
    /// are capped here, and the caps are the only thing standing between the endpoint and a
    /// table filled by a loop.
    /// </summary>
    Task<ErrorReportOutcome> SubmitAsync(Guid? userId, ErrorReportInput input, CancellationToken ct);

    /// <summary>
    /// Deletes every report older than <see cref="ErrorReportService.Retention"/>, reviewed or
    /// not. Returns how many went.
    /// </summary>
    Task<int> PruneAsync(CancellationToken ct);
}

public sealed class ErrorReportService(
    AppDbContext db,
    ILogger<ErrorReportService> logger,
    TimeProvider? time = null) : IErrorReportService
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    public const int MaxMessage = 500;
    public const int MaxStackTrace = 8_000;
    public const int MaxState = 32_000;
    public const int MaxLog = 16_000;

    /// <summary>
    /// One phone, one day. A game that fails the same way every hand would otherwise send a
    /// report a hand; twenty is far more than one person needs to show a problem.
    /// </summary>
    public const int PerInstallPerDay = 20;

    /// <summary>
    /// Everybody, one hour. The ceiling against a bad release that fails for every player at
    /// once, or someone posting by hand: past it the table stops growing and the log says so.
    /// </summary>
    public const int AllPerHour = 300;

    /// <summary>
    /// How long a report is kept: the user's choice (3 October), and what the privacy policy
    /// promises -- "at most 90 days". Long enough to see a fault, fix it and watch the fix hold;
    /// a report older than that is about a build nobody plays any more.
    /// </summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    public async Task<int> PruneAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow() - Retention;
        int deleted = await db.ErrorReports.Where(e => e.CreatedAt < cutoff).ExecuteDeleteAsync(ct);

        if (deleted > 0)
            logger.LogInformation("Error reports pruned: {Count} older than {Days} days", deleted, Retention.TotalDays);

        return deleted;
    }

    public async Task<ErrorReportOutcome> SubmitAsync(Guid? userId, ErrorReportInput input, CancellationToken ct)
    {
        string installId = Clip(input.InstallId, 64);
        string kind = Clip(input.Kind, 32);

        if (installId.Length == 0 || kind.Length == 0) return ErrorReportOutcome.Invalid;

        var now = clock.GetUtcNow();

        int fromInstall = await db.ErrorReports.CountAsync(
            e => e.InstallId == installId && e.CreatedAt > now.AddDays(-1), ct);

        if (fromInstall >= PerInstallPerDay) return ErrorReportOutcome.Limited;

        int fromAll = await db.ErrorReports.CountAsync(e => e.CreatedAt > now.AddHours(-1), ct);

        if (fromAll >= AllPerHour)
        {
            logger.LogWarning("Error report dropped: {Count} in the last hour, the limit is {Limit}", fromAll, AllPerHour);
            return ErrorReportOutcome.Limited;
        }

        var report = new ErrorReport
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            InstallId = installId,
            Kind = kind,
            Mode = Clip(input.Mode, 32),
            Message = Clip(input.Message, MaxMessage),
            StackTrace = NullIfEmpty(Clip(input.StackTrace, MaxStackTrace)),
            State = AsJson(input.State),
            Log = NullIfEmpty(Tail(input.Log, MaxLog)),
            AppVersion = Clip(input.AppVersion, 32),
            Device = Clip(input.Device, 200),
            OccurredAt = input.OccurredAt,
            CreatedAt = now
        };

        db.ErrorReports.Add(report);
        await db.SaveChangesAsync(ct);

        // The line a review starts from, at warning level so it stands out of the journal.
        logger.LogWarning("Error report {ReportId}: {Kind} in {Mode}, v{Version}: {Message}",
            report.Id, report.Kind, report.Mode, report.AppVersion, report.Message);

        return ErrorReportOutcome.Stored;
    }

    /// <summary>
    /// The board as it came, if it is JSON and fits; otherwise kept as a JSON string, so nothing
    /// the game sent is lost and the column still only holds JSON. Too long is cut and kept as a
    /// string too: half an object does not parse.
    /// </summary>
    public static string AsJson(string? state)
    {
        if (string.IsNullOrWhiteSpace(state)) return "{}";

        if (state.Length <= MaxState)
        {
            try
            {
                using var _ = JsonDocument.Parse(state);
                return state;
            }
            catch (JsonException)
            {
                // Falls through to being kept as text.
            }
        }

        return JsonSerializer.Serialize(state.Length > MaxState ? state[..MaxState] : state);
    }

    private static string Clip(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return "";
        value = value.Trim();
        return value.Length > max ? value[..max] : value;
    }

    /// <summary>The end of a log is the part that explains it, so a long one loses its start.</summary>
    private static string Tail(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Length > max ? value[^max..] : value;
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
