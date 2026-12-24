namespace TripleBackend.Services;

/// <summary>Why a series stopped. Decides who won it, so it travels with the closure.</summary>
public enum SeriesEndReason
{
    /// <summary>Someone reached <see cref="Series.GamesToWin"/>.</summary>
    Reached,

    /// <summary>Nobody asked for another hand. Whoever is ahead has won it.</summary>
    Declined,

    /// <summary>One side walked away mid-series. They lose it however the games stood.</summary>
    Forfeit
}

/// <summary>
/// A match, in the sense the players mean: one or more hands played by the same two people,
/// running until someone has won five games or nobody asks for another. A <see cref="Match"/>
/// is a single hand, and a rematch builds a brand new one — so without this there is nothing
/// that survives from one hand to the next, and nothing a rating could be attached to.
///
/// Five is a ceiling rather than a target. The point is not to hold players in a long session;
/// it is that a series cannot run forever, so it ends and they go back to the menu.
///
/// Lives in memory alongside the match table. A series interrupted by a deploy is lost and
/// rates nobody, which is what already happens to matches in progress.
/// </summary>
public sealed class Series
{
    /// <summary>Games needed to take the series.</summary>
    public const int GamesToWin = 5;

    public required Guid Id { get; init; }
    public required Guid PlayerAUserId { get; init; }
    public required Guid PlayerBUserId { get; init; }
    public required DateTimeOffset StartedAt { get; init; }

    public int GamesA { get; private set; }
    public int GamesB { get; private set; }

    /// <summary>How many hands have been played, whether or not they scored.</summary>
    public int HandsPlayed { get; private set; }

    /// <summary>
    /// How many of those hands each side won. Not derivable from the two scores above, which
    /// count the 1/2/3 a hand is worth rather than the hands themselves.
    /// </summary>
    public int HandsWonA { get; private set; }
    public int HandsWonB { get; private set; }

    /// <summary>
    /// Guards the score against a hand resolving while the series is being closed from
    /// another path — the same collision <see cref="Match.ResultSent"/> exists for, one level
    /// up. A disconnect and a final trick can land together.
    /// </summary>
    public Lock Gate { get; } = new();

    /// <summary>
    /// Set once, under <see cref="Gate"/>. A series rates its players exactly once: it can be
    /// reached from four directions and two of them can fire at the same moment.
    /// </summary>
    public bool Closed { get; set; }

    /// <summary>
    /// Nonzero once either player has closed chat. Here and not on <see cref="Match"/> because
    /// this is the object that survives from one hand to the next: a Match is a single hand and
    /// a rematch builds a new one, so a switch held down there came back on with the second
    /// game. Either side can throw it, and it stays thrown for the rest of the series.
    ///
    /// An int rather than a bool because Interlocked cannot take a bool, and a field rather
    /// than a property for the same reason: it is set from the hub, outside <see cref="Gate"/>,
    /// and all that is asked of it is that one of two racing presses wins.
    /// </summary>
    public int ChatOff;

    /// <summary>
    /// Who led the last hand of this series, null before the first. The first hand is a coin
    /// flip and every hand after it goes to the other player, so the lead -- and the deal, which
    /// the client draws from the side that does not lead -- alternates the way How to Play says
    /// it does. Written only in <see cref="MatchmakingService"/>, under its queue lock.
    /// </summary>
    public Guid? LastStarterUserId { get; set; }

    public bool IsOver => GamesA >= GamesToWin || GamesB >= GamesToWin;

    public bool IsPlayerA(Guid userId) => PlayerAUserId == userId;

    public static Series Open(Guid playerA, Guid playerB) => new()
    {
        Id = Guid.CreateVersion7(),
        PlayerAUserId = playerA,
        PlayerBUserId = playerB,
        StartedAt = DateTimeOffset.UtcNow
    };

    /// <summary>
    /// Adds the games a finished hand was worth. Caller must hold <see cref="Gate"/>.
    /// Both sides scoring zero is a drawn hand and still counts as played.
    /// </summary>
    public void AddHand(int pointsA, int pointsB)
    {
        int gamesA = MatchOutcome.GamesFor(pointsA);
        int gamesB = MatchOutcome.GamesFor(pointsB);

        GamesA += gamesA;
        GamesB += gamesB;

        //At most one of these can be non-zero: a hand is 240 points and winning one takes 121,
        //so both sides clearing the bar is arithmetically impossible. Written as if-else all the
        //same, so a change to GamesFor cannot quietly count one hand as won by both.
        if (gamesA > 0) HandsWonA++;
        else if (gamesB > 0) HandsWonB++;

        HandsPlayed++;
    }

    /// <summary>
    /// The result for player A. A forfeit ignores the score entirely: leaving loses the
    /// series however far ahead the leaver was, for the reason a forfeit loses a hand —
    /// otherwise a player four games down closes the app and pays nothing for it.
    /// </summary>
    public string ResultForA(SeriesEndReason reason, Guid? leaverId = null)
    {
        if (reason == SeriesEndReason.Forfeit && leaverId is not null)
            return MatchOutcome.ForForfeit(IsPlayerA(leaverId.Value));

        return MatchOutcome.FromPoints(GamesA, GamesB);
    }

    /// <summary>Glicko-2's view of the same result: 1, 0.5 or 0 for player A.</summary>
    public double ScoreForA(SeriesEndReason reason, Guid? leaverId = null) =>
        ResultForA(reason, leaverId) switch
        {
            MatchOutcome.Win => 1.0,
            MatchOutcome.Loss => 0.0,
            _ => 0.5
        };
}
