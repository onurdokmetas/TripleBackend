namespace TripleBackend.Services;

/// <summary>
/// Why a match stopped. It travels to the client because the score alone cannot tell the
/// two cases apart: a forfeit can leave the winner behind on points, and an end screen
/// that reads "kazandin 20-45" without saying why looks like a bug.
/// </summary>
public enum MatchEndReason
{
    /// <summary>Played out to the last trick.</summary>
    Completed,

    /// <summary>One side walked away while the match was still live.</summary>
    Forfeit
}

/// <summary>
/// Turns a finished match into the result string each side is told. Kept free of the hub
/// and the match object so the rule itself can be called straight from the tests, the
/// same reason <see cref="MoveClock"/> is separate.
/// </summary>
public static class MatchOutcome
{
    public const string Win = "win";
    public const string Loss = "loss";
    public const string Draw = "draw";

    /// <summary>Result of a match that was played out: the points decide.</summary>
    public static string FromPoints(int yours, int theirs) =>
        yours > theirs ? Win : yours < theirs ? Loss : Draw;

    /// <summary>
    /// Result of an abandoned match. Whoever left loses however the points stood, because
    /// the alternative rewards quitting: a player who is behind would close the app to
    /// turn a certain loss into nothing at all.
    /// </summary>
    public static string ForForfeit(bool youLeft) => youLeft ? Loss : Win;

    /// <summary>The wire form of the reason. Lowercase, like the result strings.</summary>
    public static string Wire(MatchEndReason reason) => reason switch
    {
        MatchEndReason.Forfeit => "forfeit",
        _ => "completed"
    };

    /// <summary>
    /// How many games a hand is worth to the side that took <paramref name="points"/> of the
    /// 240 in the deck. Winning by more is worth more: past halfway is one game, 161 is two,
    /// 211 is three.
    ///
    /// Both sides can come away with nothing — 120-120 — and only that way, since two players
    /// cannot both clear 120 out of 240. Nobody moves towards the series in that hand.
    ///
    /// This feeds the series score, never the rating. Glicko-2 takes win/draw/loss and nothing
    /// else; margin of victory is a statistic here, not a strength signal, because how large a
    /// hand was won by turns mostly on the deal.
    /// </summary>
    public static int GamesFor(int points) => points switch
    {
        >= 211 => 3,
        >= 161 => 2,
        >= 121 => 1,
        _ => 0
    };
}
