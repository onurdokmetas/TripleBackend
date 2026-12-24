using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

/// <summary>One day and mode as the game counted it. Every field is optional on the wire.</summary>
public sealed record UsageDayInput(string? Day, string? Mode, int Seconds, int Entries);

/// <summary>What the game sends: its install, its version, and the days it has not yet had taken.</summary>
public sealed record UsageInput(string? InstallId, string? AppVersion, List<UsageDayInput>? Days);

public enum UsageOutcome
{
    Stored,

    /// <summary>Over the limit on new rows. The game treats it as taken, like an error report.</summary>
    Limited,

    /// <summary>No install id -- nothing to put the time against.</summary>
    Invalid,

    /// <summary>Lost a race with another send from the same phone. Sent again, it goes in.</summary>
    Retry
}

public interface IUsageService
{
    /// <summary>
    /// Writes the days down, each over whatever that install sent for it before. Anonymous like
    /// the error reports, because the games it is mostly about are played without an account,
    /// so everything that arrives is checked and capped here.
    /// </summary>
    Task<UsageOutcome> SubmitAsync(Guid? userId, UsageInput input, CancellationToken ct);

    /// <summary>Deletes the days older than <see cref="UsageService.Retention"/>. Returns how many went.</summary>
    Task<int> PruneAsync(CancellationToken ct);
}

public sealed class UsageService(
    AppDbContext db,
    ILogger<UsageService> logger,
    TimeProvider? time = null) : IUsageService
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    /// <summary>
    /// The parts of the game, as the game names them: an online match, practice (the computer's
    /// cards face up), single player (face down), the lesson, the how-to-play pages, and
    /// everything else -- menus, social, settings -- so the parts can be seen against the whole.
    /// And "queue", the time spent waiting for an opponent: it runs alongside the parts rather
    /// than being one of them, since the player can play the computer while waiting.
    ///
    /// "trainingstep" is not time at all: its entries are the furthest step of the lesson the
    /// install reached that day, and its seconds are zero. The user's question (31 October) is
    /// where the lesson loses players, which the time spent in it cannot say. The game numbers
    /// the steps: 1 started, 2 the card values tapped past (from versionCode 184), then one per
    /// line of the lesson, then the script done, then the lesson's game played to the end.
    /// </summary>
    public static readonly HashSet<string> Modes = ["online", "practice", "single", "training", "howtoplay", "other", "queue", "trainingstep"];

    /// <summary>A day has no more than this many seconds, whatever a phone says.</summary>
    public const int MaxSeconds = 86_400;

    /// <summary>Starting a game a minute all day long is 1440; past this it is not a player.</summary>
    public const int MaxEntries = 2_000;

    /// <summary>Seven modes a day, and a phone offline for a week holds a week of them.</summary>
    public const int MaxDaysPerSend = 60;

    /// <summary>
    /// How far back a day is still taken. The game keeps a day until the server has it, so a
    /// phone that was offline for a while still gets its days in; older than this is dropped.
    /// </summary>
    public const int OldestDay = 30;

    /// <summary>
    /// Everybody, one hour, new rows only. An install writes at most seven a day, so this is some
    /// seven hundred phones starting their day in the same hour -- and the ceiling against someone
    /// posting made-up install ids. Updating a row that is already there is never limited.
    /// </summary>
    public const int NewRowsPerHour = 5_000;

    /// <summary>
    /// How long a day is kept: a year, so a season can be compared with the one before. The
    /// rows hold no more than a random id, a time and a version.
    /// </summary>
    public const int RetentionDays = 365;

    public static readonly TimeSpan Retention = TimeSpan.FromDays(RetentionDays);

    public async Task<int> PruneAsync(CancellationToken ct)
    {
        var cutoff = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-RetentionDays);
        int deleted = await db.UsageDays.Where(u => u.Day < cutoff).ExecuteDeleteAsync(ct);

        if (deleted > 0)
            logger.LogInformation("Usage days pruned: {Count} older than {Days} days", deleted, RetentionDays);

        return deleted;
    }

    public async Task<UsageOutcome> SubmitAsync(Guid? userId, UsageInput input, CancellationToken ct)
    {
        string installId = Clip(input.InstallId, 64);
        if (installId.Length == 0) return UsageOutcome.Invalid;

        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        string version = Clip(input.AppVersion, 32);

        // The same day and mode twice in one send: the larger wins, as it would across sends.
        var days = new Dictionary<(DateOnly Day, string Mode), (int Seconds, int Entries)>();

        foreach (var d in (input.Days ?? []).Take(MaxDaysPerSend))
        {
            if (d is null) continue;

            string mode = Clip(d.Mode, 16).ToLowerInvariant();
            if (!Modes.Contains(mode)) continue;

            if (!DateOnly.TryParseExact(d.Day?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day))
                continue;

            // A phone's clock can be a day ahead of UTC's; further than that, or older than
            // the window, is not a day worth keeping.
            if (day > today.AddDays(1) || day < today.AddDays(-OldestDay)) continue;

            int seconds = Math.Clamp(d.Seconds, 0, MaxSeconds);
            int entries = Math.Clamp(d.Entries, 0, MaxEntries);

            if (days.TryGetValue((day, mode), out var seen))
            {
                seconds = Math.Max(seconds, seen.Seconds);
                entries = Math.Max(entries, seen.Entries);
            }

            days[(day, mode)] = (seconds, entries);
        }

        if (days.Count == 0) return UsageOutcome.Stored;

        // A token can outlive its account by a few minutes. The time is kept without it rather
        // than refused by the foreign key -- refused, the game would send it again for ever.
        if (userId is not null && !await db.Users.AnyAsync(u => u.Id == userId, ct)) userId = null;

        var dates = days.Keys.Select(k => k.Day).Distinct().ToList();
        var existing = await db.UsageDays
            .Where(u => u.InstallId == installId && dates.Contains(u.Day))
            .ToListAsync(ct);

        var outcome = UsageOutcome.Stored;
        bool? roomForNew = null;

        foreach (var ((day, mode), (seconds, entries)) in days)
        {
            var row = existing.FirstOrDefault(u => u.Day == day && u.Mode == mode);

            if (row is null)
            {
                roomForNew ??= await db.UsageDays.CountAsync(u => u.CreatedAt > now.AddHours(-1), ct) < NewRowsPerHour;

                if (roomForNew == false)
                {
                    outcome = UsageOutcome.Limited;
                    continue;
                }

                db.UsageDays.Add(new UsageDay
                {
                    InstallId = installId,
                    Day = day,
                    Mode = mode,
                    Seconds = seconds,
                    Entries = entries,
                    UserId = userId,
                    AppVersion = version,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                continue;
            }

            // The game counts a day upward and sends all of it, so the larger is the newer. A
            // stale copy arriving late -- a send that was thought lost -- cannot take time away.
            if (seconds <= row.Seconds && entries <= row.Entries) continue;

            row.Seconds = Math.Max(row.Seconds, seconds);
            row.Entries = Math.Max(row.Entries, entries);
            if (userId is not null) row.UserId = userId;
            if (version.Length > 0) row.AppVersion = version;
            row.UpdatedAt = now;
        }

        if (outcome == UsageOutcome.Limited)
            logger.LogWarning("Usage rows dropped: {Limit} new rows in the last hour", NewRowsPerHour);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two sends from one phone at the same moment both inserting the same new day. The
            // first one's row is in; this one is told to come again, and then it updates it.
            return UsageOutcome.Retry;
        }

        return outcome;
    }

    private static string Clip(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return "";
        value = value.Trim();
        return value.Length > max ? value[..max] : value;
    }
}
