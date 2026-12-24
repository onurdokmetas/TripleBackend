namespace TripleBackend.Models;

/// <summary>
/// A finished series, written once when it closes. Only closed series are here: one still being
/// played lives in memory, and a series interrupted by a restart rates nobody.
///
/// The ratings on either side of it are recorded as well, so a standing can be read back to the
/// results that produced it. Without them a rating is a number with no history, and the first
/// question anyone asks about a rating is why it moved.
/// </summary>
public class MatchSeries
{
    public Guid Id { get; set; }

    //Null once that player has deleted their account: the series stays, so the other player's
    //record still adds up, but it no longer points at anybody -- the user's rule for deletion.
    public Guid? PlayerAId { get; set; }
    public Guid? PlayerBId { get; set; }

    public User? PlayerA { get; set; }
    public User? PlayerB { get; set; }

    public int GamesA { get; set; }
    public int GamesB { get; set; }

    /// <summary>Hands played, including drawn ones that scored nothing.</summary>
    public int HandsPlayed { get; set; }

    //How many hands each side actually won, which GamesA and GamesB cannot answer: those sum
    //the 1/2/3 a hand is worth, and a total of 5 is three hands or two. Recorded so the users'
    //running counts have something to be rebuilt from. Hands neither side won are the drawn
    //ones: HandsPlayed - HandsWonA - HandsWonB.
    public int HandsWonA { get; set; }
    public int HandsWonB { get; set; }

    /// <summary>win | loss | draw, from player A's side.</summary>
    public required string ResultForA { get; set; }

    /// <summary>reached | declined | forfeit</summary>
    public required string EndReason { get; set; }

    /// <summary>Who walked away, when that is why it ended.</summary>
    public Guid? LeaverId { get; set; }

    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }

    //Ratings before and after, both sides.
    public double RatingABefore { get; set; }
    public double RatingAAfter { get; set; }
    public double RatingBBefore { get; set; }
    public double RatingBAfter { get; set; }
}
