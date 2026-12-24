using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Authorization;
using TripleBackend.Data;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>
/// A player's public profile.
///
/// <paramref name="Provisional"/> says the rating has not settled — Glicko-2's deviation is
/// still wide, meaning the number rests on too few series. Sent as its own flag rather than
/// leaving the client to reason about deviations, and it is also why such a player does not
/// appear on the leaderboard yet.
///
/// <paramref name="Friendship"/> is the one thing here that is not about the player alone: it
/// is where the caller stands with them. It belongs in this answer because the alternative is
/// the screen remembering what it did — and a remembered "(asked)" keeps saying so after the
/// other side has answered, which is exactly what it did. <paramref name="FriendshipId"/> and
/// <paramref name="UserId"/> come along only when a friendship row exists, because they are
/// what acting on it takes; the friend list already names both for the same rows.
///
/// <paramref name="Reported"/>: the caller has reported this player within the last week
/// (ReportService.RepeatWindow), so the screen says "reported" rather than offering it again.
///
/// <paramref name="Picture"/> is Google's picture address as stored, which the client resizes
/// by rewriting its size suffix; <paramref name="Country"/> the two letters before the name.
/// Both null when unknown.
/// </summary>
public sealed record PlayerProfile(
    string Username,
    int Rating,
    bool Provisional,
    int SeriesPlayed,
    int SeriesWon,
    int SeriesLost,
    int SeriesDrawn,
    int GamesWon,
    int HandsPlayed,
    int HandsWon,
    int HandsLost,
    int HandsDrawn,
    bool Online,
    string Friendship,
    Guid? FriendshipId,
    Guid? UserId,
    bool Reported,
    string? Picture,
    string? Country);

[ApiController]
[Route("api/players")]
[Authorize]
public sealed class PlayersController(
    AppDbContext db,
    IOnlineTracker online,
    IFriendshipService friends,
    IBlockService blocks,
    IReportService reports) : ControllerBase
{
    /// <summary>Matches the leaderboard's bar, so the two never disagree about who has settled.</summary>
    private const double SettledDeviation = 150.0;

    /// <summary>
    /// Looked up by name rather than id: a player reaches a profile from a leaderboard row or a
    /// friend list, and the name is what they have in hand. Ratings and counts, plus where the
    /// caller stands with them — nothing here says who the account belongs to unless the two are
    /// already joined by a friendship row.
    /// </summary>
    [HttpGet("{username}")]
    public async Task<IActionResult> Get(string username, CancellationToken ct)
    {
        var viewer = User.GetUserId();
        if (viewer is null) return Unauthorized();

        string normalized = Usernames.Fold(username);

        var player = await db.Users
            .Where(u => u.UsernameNormalized == normalized)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.Rating,
                u.RatingDeviation,
                u.SeriesPlayed,
                u.SeriesWon,
                u.SeriesLost,
                u.SeriesDrawn,
                u.GamesWon,
                u.HandsPlayed,
                u.HandsWon,
                u.HandsLost,
                u.HandsDrawn,
                u.PictureUrl,
                u.CountryCode
            })
            .FirstOrDefaultAsync(ct);

        if (player?.Username is null) return NotFound();

        var relation = await friends.RelationAsync(viewer.Value, player.Id, ct);

        // A block outranks whatever the friendship row says, and it is reported through the
        // relation the client already reads rather than a field of its own: "blocked" was
        // already in that vocabulary, waiting for the feature that would produce it.
        //
        // Asked here rather than inside FriendshipService so that service stays about
        // friendship. The two facts are combined by the screen that needs them combined.
        if (await blocks.HasBlockedAsync(viewer.Value, player.Id, ct))
            relation = relation with { State = "blocked" };

        return Ok(new PlayerProfile(
            DisplayNames.ForDisplay(player.Username),
            (int)Math.Round(player.Rating),
            player.RatingDeviation > SettledDeviation,
            player.SeriesPlayed,
            player.SeriesWon,
            player.SeriesLost,
            player.SeriesDrawn,
            player.GamesWon,
            player.HandsPlayed,
            player.HandsWon,
            player.HandsLost,
            player.HandsDrawn,
            online.IsOnline(player.Id),
            relation.State,
            relation.FriendshipId,
            relation.FriendshipId is null ? null : player.Id,
            await reports.HasReportedRecentlyAsync(viewer.Value, player.Id, ct),
            player.PictureUrl,
            player.CountryCode));
    }
}
