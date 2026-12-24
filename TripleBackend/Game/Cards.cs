namespace TripleBackend.Game;

public enum Suit
{
    Heart = 0,
    Diamond = 1,
    Club = 2,
    Spade = 3
}

public enum Rank
{
    Ace = 1,
    Two,
    Three,
    Four,
    Five,
    Six,
    Seven,
    Eight,
    Nine,
    Ten,
    Jack,
    Queen,
    King
}

public readonly record struct Card(Suit Suit, Rank Rank)
{
    /// <summary>Compact wire form, e.g. "Heart:Ace".</summary>
    public override string ToString() => Suit + ":" + Rank;
}

public static class GameRules
{
    /// <summary>
    /// Trick-taking strength, which is not the same as the face order: Three beats Ace,
    /// Ace beats Two, and Two beats King. Everything below King keeps its face value.
    /// </summary>
    public static int Strength(Rank rank) => rank switch
    {
        Rank.Three => 16,
        Rank.Ace => 15,
        Rank.Two => 14,
        _ => (int)rank
    };

    /// <summary>
    /// Card points. The whole deck is worth 240: four each of 30/11/10/4/3/2.
    /// </summary>
    public static int Points(Rank rank) => rank switch
    {
        Rank.Three => 30,
        Rank.Ace => 11,
        Rank.Two => 10,
        Rank.King => 4,
        Rank.Queen => 3,
        Rank.Jack => 2,
        _ => 0
    };

    /// <summary>
    /// True when the card led wins the trick. Trump beats any non-trump; within the same
    /// suit the stronger card wins; and an off-suit answer never beats the lead, which is
    /// why discarding a high card on a suit you cannot follow is throwing it away.
    /// </summary>
    public static bool LeadWins(Card lead, Card answer, Suit trump)
    {
        bool leadIsTrump = lead.Suit == trump;
        bool answerIsTrump = answer.Suit == trump;

        if (leadIsTrump && !answerIsTrump) return true;
        if (!leadIsTrump && answerIsTrump) return false;

        // Same suit covers both "both trumps" and "both of the same plain suit".
        if (lead.Suit == answer.Suit)
            return Strength(lead.Rank) > Strength(answer.Rank);

        return true;
    }

    /// <summary>Full 52 card deck in a fixed order; shuffling is the caller's job.</summary>
    public static List<Card> BuildDeck()
    {
        var deck = new List<Card>(52);

        foreach (Suit suit in Enum.GetValues<Suit>())
            for (int rank = 1; rank <= 13; rank++)
                deck.Add(new Card(suit, (Rank)rank));

        return deck;
    }

    /// <summary>
    /// Fisher-Yates using a cryptographic source. A predictable shuffle is a cheat
    /// vector: anyone who can guess the seed knows the opponent's hand.
    /// </summary>
    public static void Shuffle(List<Card> deck)
    {
        for (int i = deck.Count - 1; i > 0; i--)
        {
            int j = System.Security.Cryptography.RandomNumberGenerator.GetInt32(i + 1);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }
    }

    public static int TotalPoints(IEnumerable<Card> cards) => cards.Sum(c => Points(c.Rank));
}
