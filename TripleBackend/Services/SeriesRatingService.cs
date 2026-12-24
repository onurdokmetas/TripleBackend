using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

public interface ISeriesRatingService
{
    /// <summary>
    /// Settles a finished series: rates both players and writes the row. Called once per
    /// series — <see cref="IMatchFlowService.CloseSeriesAsync"/> guarantees that.
    /// </summary>
    Task RecordAsync(Series series, SeriesEndReason reason, Guid? leaverId);
}

/// <summary>
/// Turns a closed series into two new ratings and one row of history.
///
/// Opens its own scope because the flow service that calls it is a singleton and the database
/// context is scoped — a match outlives any request, so there is no ambient one to borrow.
/// </summary>
public sealed class SeriesRatingService(
    IServiceScopeFactory scopeFactory,
    ILogger<SeriesRatingService> logger) : ISeriesRatingService
{
    public async Task RecordAsync(Series series, SeriesEndReason reason, Guid? leaverId)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var players = await db.Users
            .Where(u => u.Id == series.PlayerAUserId || u.Id == series.PlayerBUserId)
            .ToListAsync();

        var playerA = players.FirstOrDefault(u => u.Id == series.PlayerAUserId);
        var playerB = players.FirstOrDefault(u => u.Id == series.PlayerBUserId);

        if (playerA is null || playerB is null)
        {
            // Should not happen: every account holds a row, the editor's dev sign-in included,
            // and the hub cannot be reached without one. Worth a line rather than an exception,
            // because the series is over either way and there is nothing to undo.
            logger.LogWarning("Series {SeriesId} not rated: player missing from the database",
                series.Id);
            return;
        }

        var beforeA = new Rating(playerA.Rating, playerA.RatingDeviation, playerA.RatingVolatility);
        var beforeB = new Rating(playerB.Rating, playerB.RatingDeviation, playerB.RatingVolatility);

        double scoreA = series.ScoreForA(reason, leaverId);

        // Both sides are measured against the ratings as they stood. Updating A first and then
        // rating B against the new value would make the pair's ratings depend on which of them
        // the loop happened to reach first.
        var afterA = Glicko2.Update(beforeA, beforeB, scoreA);
        var afterB = Glicko2.Update(beforeB, beforeA, 1.0 - scoreA);

        var now = DateTimeOffset.UtcNow;
        string resultForA = series.ResultForA(reason, leaverId);

        int handsDrawn = series.HandsPlayed - series.HandsWonA - series.HandsWonB;

        Apply(playerA, afterA, resultForA, series.GamesA,
            series.HandsWonA, series.HandsWonB, handsDrawn, now);

        Apply(playerB, afterB, Mirror(resultForA), series.GamesB,
            series.HandsWonB, series.HandsWonA, handsDrawn, now);

        db.MatchSeries.Add(new MatchSeries
        {
            Id = series.Id,
            PlayerAId = playerA.Id,
            PlayerBId = playerB.Id,
            GamesA = series.GamesA,
            GamesB = series.GamesB,
            HandsPlayed = series.HandsPlayed,
            HandsWonA = series.HandsWonA,
            HandsWonB = series.HandsWonB,
            ResultForA = resultForA,
            EndReason = reason.ToString().ToLowerInvariant(),
            LeaverId = leaverId,
            StartedAt = series.StartedAt,
            EndedAt = now,
            RatingABefore = beforeA.Value,
            RatingAAfter = afterA.Value,
            RatingBBefore = beforeB.Value,
            RatingBAfter = afterB.Value
        });

        await db.SaveChangesAsync();

        logger.LogInformation(
            "Series {SeriesId} rated: {A} {RatingABefore:F0}->{RatingAAfter:F0}, {B} {RatingBBefore:F0}->{RatingBAfter:F0}",
            series.Id, playerA.Email, beforeA.Value, afterA.Value,
            playerB.Email, beforeB.Value, afterB.Value);
    }

    /// <summary>
    /// Everything one player takes away from the series. <paramref name="gamesWon"/> is the
    /// 1/2/3-a-hand total; the three hand counts after it are hands, and they are kept apart
    /// for the reason the fields are — see <see cref="User.HandsPlayed"/>.
    /// </summary>
    private static void Apply(
        User user, Rating rating, string result, int gamesWon,
        int handsWon, int handsLost, int handsDrawn, DateTimeOffset now)
    {
        user.Rating = rating.Value;
        user.RatingDeviation = rating.Deviation;
        user.RatingVolatility = rating.Volatility;
        user.RatedAt = now;

        user.SeriesPlayed++;
        user.GamesWon += gamesWon;

        //Summed rather than counted from a total, so the identity the profile shows holds for
        //every series added: played is the sum of the other three, here and therefore there.
        user.HandsWon += handsWon;
        user.HandsLost += handsLost;
        user.HandsDrawn += handsDrawn;
        user.HandsPlayed += handsWon + handsLost + handsDrawn;

        switch (result)
        {
            case MatchOutcome.Win: user.SeriesWon++; break;
            case MatchOutcome.Loss: user.SeriesLost++; break;
            default: user.SeriesDrawn++; break;
        }
    }

    private static string Mirror(string result) => result switch
    {
        MatchOutcome.Win => MatchOutcome.Loss,
        MatchOutcome.Loss => MatchOutcome.Win,
        _ => MatchOutcome.Draw
    };
}
