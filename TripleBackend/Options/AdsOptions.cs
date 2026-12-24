namespace TripleBackend.Options;

/// <summary>
/// How often a player who is not a member sees an ad. Kept here rather than in the game so the
/// numbers can be tuned after release, from what players actually do, without waiting for an
/// update to reach every phone. The game carries the same numbers as its fallback.
///
/// The rule the client applies: never within <see cref="MinSecondsBetweenAds"/> of the last ad,
/// and then after <see cref="SeriesPerAd"/> online series, or after one series that alone ran
/// <see cref="LongSeriesSeconds"/>. A player's first <see cref="NewPlayerFreeSeries"/> series
/// show none.
/// </summary>
public class AdsOptions
{
    public const string SectionName = "Ads";

    /// <summary>
    /// A little under two games played to the end: one measured at 134 seconds on 29 September.
    /// </summary>
    public int MinSecondsBetweenAds { get; set; } = 240;

    public int SeriesPerAd { get; set; } = 2;

    /// <summary>
    /// The same two games' worth of play, when it happens inside one series: a series of nine
    /// one-point games runs twenty minutes, and waiting for a second series after it would be
    /// counting the wrong thing.
    /// </summary>
    public int LongSeriesSeconds { get; set; } = 240;

    /// <summary>
    /// Counted on the account, so reinstalling does not start the grace again. The user chose
    /// three: a new player who has not found anyone to play yet is the easiest one to lose.
    /// </summary>
    public int NewPlayerFreeSeries { get; set; } = 3;

    /// <summary>
    /// Away from the game this long, the count and the clock both start again: a player coming
    /// back after a long break does not meet an ad owed from the last visit. Shorter breaks
    /// change nothing, so closing the game between two series does not dodge one -- the wait
    /// would cost more play than the ad does. The user's rule (30 September); 30 minutes is the
    /// first guess.
    /// </summary>
    public int IdleResetSeconds { get; set; } = 1800;
}
