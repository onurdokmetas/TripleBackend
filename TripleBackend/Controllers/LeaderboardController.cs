using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Authorization;
using TripleBackend.Data;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>
/// One row. <paramref name="Rank"/> is null for a player who has no place yet — they are still
/// shown their own rating, just not a position among people whose ratings mean something.
/// </summary>
public sealed record LeaderboardEntry(int? Rank, string Username, int Rating, int SeriesWon, int GamesWon);

public sealed record LeaderboardResponse(LeaderboardEntry[] Top, LeaderboardEntry? You);

[ApiController]
[Route("api/leaderboard")]
[Authorize]
public sealed class LeaderboardController(AppDbContext db) : ControllerBase
{
    private const int TopCount = 10;

    /// <summary>
    /// How settled a rating has to be to appear. Glicko-2 starts everyone at a deviation of
    /// 350, and a first win off that moves the rating by well over a hundred points — so
    /// without a bar the top of the table would be whoever won their first series most
    /// recently, not who is any good. Ten rows makes this worse, not better: there is no
    /// depth for such a player to be lost in.
    /// </summary>
    private const double MaxDeviation = 150.0;

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        // Nobody without a name: a table of blanks is not a table, and every account gets one.
        var ranked = db.Users
            .Where(u => u.Username != null && u.RatingDeviation <= MaxDeviation);

        var top = await ranked
            .OrderByDescending(u => u.Rating)
            .ThenBy(u => u.Id)             // stable, so two equal ratings do not swap around
            .Take(TopCount)
            .Select(u => new { u.Username, u.Rating, u.SeriesWon, u.GamesWon })
            .ToListAsync(ct);

        var entries = top
            .Select((u, index) => new LeaderboardEntry(
                index + 1, Display(u.Username!), (int)Math.Round(u.Rating), u.SeriesWon, u.GamesWon))
            .ToArray();

        var me = await db.Users
            .Where(u => u.Id == userId.Value)
            .Select(u => new { u.Username, u.Rating, u.RatingDeviation, u.SeriesWon, u.GamesWon })
            .FirstOrDefaultAsync(ct);

        if (me?.Username is null) return Ok(new LeaderboardResponse(entries, null));

        // Counted rather than read off the page: the player is usually nowhere near the top ten.
        int? rank = null;
        if (me.RatingDeviation <= MaxDeviation)
        {
            rank = await ranked.CountAsync(u => u.Rating > me.Rating, ct) + 1;
        }

        var you = new LeaderboardEntry(
            rank, Display(me.Username), (int)Math.Round(me.Rating), me.SeriesWon, me.GamesWon);

        return Ok(new LeaderboardResponse(entries, you));
    }

    /// <summary>
    /// Names leave already arranged, because the client draws them with legacy UI.Text and a
    /// username may be in any script — the leaderboard is as much a place for an Arabic name to
    /// appear as the match screen is.
    /// </summary>
    private static string Display(string username) => DisplayNames.ForDisplay(username);
}
