using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Authorization;
using TripleBackend.Data;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>One name the player has faced, and whether they are reachable right now.</summary>
public sealed record RecentOpponent(string Username, bool Online);

/// <summary>
/// Wrapped rather than sent as a bare array, and not for taste: the client reads JSON with
/// Unity's JsonUtility, which cannot deserialise a top-level array at all.
/// </summary>
public sealed record RecentOpponentsResponse(RecentOpponent[] Opponents);

/// <summary>
/// Who this player has been up against lately.
///
/// Its own route rather than another verb on <c>api/players</c>: that controller answers on
/// <c>{username}</c>, and a literal segment beside it would make "recent" a name nobody could
/// ever look up.
/// </summary>
[ApiController]
[Route("api/opponents")]
[Authorize]
public sealed class OpponentsController(AppDbContext db, IOnlineTracker online) : ControllerBase
{
    /// <summary>
    /// How many names the screen shows. Ten rather than five since the screen was first
    /// built: the list plus its way out is eleven rows, and a list screen holds twelve.
    /// </summary>
    private const int RecentCount = 10;

    /// <summary>
    /// The last few distinct opponents, most recent first. Distinct is the point: someone who
    /// played four series in a row against the same person should still see other names behind
    /// them, which is why this groups rather than taking the last <see cref="RecentCount"/> rows.
    ///
    /// Read off MatchSeries, which already holds every finished series. Only finished ones are
    /// there, so a match in progress never appears — the list is history, not who is on screen.
    /// </summary>
    [HttpGet("recent")]
    public async Task<IActionResult> Recent(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        Guid me = userId.Value;

        //Grouped and ordered in the database rather than paged into memory: taking "the last
        //fifty rows and deduplicating" would quietly stop finding the fifth name for anyone who
        //plays the same opponent often enough.
        var recent = await db.MatchSeries
            .Where(s => s.PlayerAId == me || s.PlayerBId == me)
            .Select(s => new
            {
                OpponentId = s.PlayerAId == me ? s.PlayerBId : s.PlayerAId,
                s.EndedAt
            })
            .GroupBy(x => x.OpponentId)
            .Select(g => new { OpponentId = g.Key, LastPlayed = g.Max(x => x.EndedAt) })
            .OrderByDescending(x => x.LastPlayed)
            .Take(RecentCount)
            .Join(db.Users,
                x => x.OpponentId,
                u => (Guid?)u.Id,
                (x, u) => new { u.Id, u.Username, x.LastPlayed })
            .OrderByDescending(x => x.LastPlayed)
            .ToListAsync(ct);

        //A row whose account has since lost its name is dropped rather than drawn blank. It
        //cannot be opened either way: every screen behind this one looks a player up by name.
        var opponents = recent
            .Where(x => x.Username is not null)
            .Select(x => new RecentOpponent(
                DisplayNames.ForDisplay(x.Username!),
                online.IsOnline(x.Id)))
            .ToArray();

        return Ok(new RecentOpponentsResponse(opponents));
    }
}
