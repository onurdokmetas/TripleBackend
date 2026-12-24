using TripleBackend.Services;

namespace TripleBackend.Models;

public class User
{
    public Guid Id { get; set; }

    /// <summary>
    /// Google's "sub" claim, from when Google was the only way in and this was the identity key.
    /// Sign-ins now go through <see cref="UserLogin"/>, one row per provider; this is still
    /// written for Google sign-ins, and is null for an account that has never used Google.
    /// </summary>
    public string? GoogleSubject { get; set; }

    /// <summary>
    /// The account's address, as a provider gave it. Null for an account opened by a provider
    /// that gave none -- a Facebook account made with a phone number, the user's choice to allow.
    /// </summary>
    public string? Email { get; set; }

    /// <summary>
    /// The same address trimmed and lower-cased: what accounts are joined by, and unique. Only
    /// set from an address a provider has verified, so it can never be claimed by typing it.
    /// </summary>
    public string? EmailNormalized { get; set; }

    public string? DisplayName { get; set; }

    public string? PictureUrl { get; set; }

    /// <summary>
    /// Two capital letters, shown before the name on the profile and to an opponent. Null until
    /// the device first reports in, and for a device that has neither a SIM nor an address the
    /// country database knows. See <see cref="Services.Countries"/> for where it comes from.
    /// </summary>
    public string? CountryCode { get; set; }

    /// <summary>
    /// The name the player chose and everyone else sees: opponents, the leaderboard, friend
    /// lists. Google's name is never shown once this is set — it carries a real identity the
    /// player never agreed to publish, and it changes whenever they edit their Google account.
    ///
    /// Null only until they pick one. Every account gets one on first sign-in.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// The same name folded for comparison — lower case and NFKC normalised. Uniqueness and
    /// lookup both go through this, never through <see cref="Username"/>: two names that look
    /// identical must not both exist, and a search must not depend on how the player typed it.
    /// </summary>
    public string? UsernameNormalized { get; set; }

    /// <summary>
    /// The chat setting from the settings screen: "on", "friends" (in a match only with a friend)
    /// or "off" (no chat anywhere). See <see cref="Services.ChatModes"/>.
    ///
    /// Kept on the account because messages to a friend are stored and delivered later: the
    /// server has to know that the person being written to has chat off even when they are not
    /// connected. The device sends it whenever it changes and on every sign-in, and the last
    /// write wins -- the setting was a device's before it was an account's.
    /// </summary>
    public string ChatMode { get; set; } = Services.ChatModes.On;

    /// <summary>
    /// Glicko-2 standing. Three numbers rather than one: the deviation says how sure the
    /// system is, and the leaderboard leans on it to keep a player with two matches off the
    /// top. Defaults are Glickman's, applied to every new account.
    /// </summary>
    public double Rating { get; set; } = Glicko2.DefaultRating;

    public double RatingDeviation { get; set; } = Glicko2.DefaultDeviation;

    public double RatingVolatility { get; set; } = Glicko2.DefaultVolatility;

    /// <summary>When the rating last moved. Lets an idle player's deviation grow correctly.</summary>
    public DateTimeOffset? RatedAt { get; set; }

    //Series counts, for the profile screen. Derivable from MatchSeries, but that table grows
    //without bound and a profile should not have to scan it.
    public int SeriesPlayed { get; set; }
    public int SeriesWon { get; set; }
    public int SeriesLost { get; set; }
    public int SeriesDrawn { get; set; }

    /// <summary>
    /// Games won across every series — the 1/2/3 a hand is worth. Kept apart from the rating
    /// on purpose: it says how commandingly hands were won, which is mostly the deal, not skill.
    /// </summary>
    public int GamesWon { get; set; }

    //Hand counts, which the profile screen reads as "games played". A separate set from
    //GamesWon above and easy to confuse with it: that one sums the 1/2/3 a hand is worth, so it
    //answers "how commandingly", while these count hands, so won + lost + drawn always equals
    //played. A profile that broke that identity would be read as a bug.
    //
    //They start at zero rather than being backfilled, and no migration can do better: a unit
    //total cannot say how many hands produced it. MatchSeries records the per-hand counts from
    //here on, so these can be rebuilt from it in future.
    public int HandsPlayed { get; set; }
    public int HandsWon { get; set; }
    public int HandsLost { get; set; }
    public int HandsDrawn { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public List<Subscription> Subscriptions { get; set; } = [];
}
