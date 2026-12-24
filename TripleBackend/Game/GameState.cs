namespace TripleBackend.Game;

public enum MoveError
{
    None = 0,
    NotYourTurn,
    CardNotInHand,
    GameOver,
    SwapNotAllowed
}

public sealed record MoveResult(
    bool Accepted,
    MoveError Error,
    bool TrickCompleted,
    bool TrickWonByA,
    Card? LeadCard,
    Card? AnswerCard,
    bool LeadWasByA = false,
    int LeadSlot = -1,
    int AnswerSlot = -1);

/// <summary>
/// Authoritative state of one multiplayer game. Everything the client is not allowed to
/// know (the shoe, the opponent's hand) lives here and never leaves except as the
/// per-player view built by <see cref="BuildViewFor"/>.
/// </summary>
public sealed class GameState
{
    private const int HandSize = 3;
    private const int TrumpCardIndex = 6;

    private readonly List<Card> deck;
    private readonly List<Card> handA = new(HandSize);
    private readonly List<Card> handB = new(HandSize);
    private readonly List<Card> wonA = [];
    private readonly List<Card> wonB = [];

    //Which hand position each card sits in. The lists above are compacted by Remove and
    //appended to by Add, but the client keeps fixed slots: a played card leaves a hole and
    //the replacement lands in that same hole. Without this mirror there is no way to tell
    //the client which slot the opponent played from, and their card animates out of the
    //wrong one. Only the position travels to the client, never the card itself.
    private readonly Card?[] slotsA = new Card?[HandSize];
    private readonly Card?[] slotsB = new Card?[HandSize];

    /// <summary>Next card to be drawn. Starts past the six dealt cards and the trump card.</summary>
    private int drawIndex = TrumpCardIndex + 1;

    public Suit Trump { get; private set; }

    /// <summary>Face-up card that set the trump suit. Drawn last, once the shoe empties.</summary>
    public Card TrumpCard { get; private set; }

    public bool TrumpCardTaken { get; private set; }

    public bool ATurn { get; private set; }

    /// <summary>Card already on the table this trick, if the leader has played.</summary>
    public Card? LeadCard { get; private set; }

    public bool LeadByA { get; private set; }

    /// <summary>Hand position the lead card came from, so the client can animate it out of
    /// the right slot. -1 when no card is on the table.</summary>
    public int LeadSlot { get; private set; } = -1;

    public int TricksPlayed { get; private set; }

    public bool IsFinished => handA.Count == 0 && handB.Count == 0 && LeadCard is null;

    public IReadOnlyList<Card> HandA => handA;
    public IReadOnlyList<Card> HandB => handB;

    public int CardsLeftInShoe => Math.Max(0, deck.Count - drawIndex) + (TrumpCardTaken ? 0 : 1);

    public GameState(bool aStarts)
    {
        deck = GameRules.BuildDeck();
        GameRules.Shuffle(deck);

        // Six cards dealt, then the trump indicator. Which physical cards go where does
        // not matter for fairness because the deck is already shuffled.
        for (int i = 0; i < HandSize; i++)
        {
            handA.Add(deck[i]);
            handB.Add(deck[HandSize + i]);
            slotsA[i] = deck[i];
            slotsB[i] = deck[HandSize + i];
        }

        TrumpCard = deck[TrumpCardIndex];
        Trump = TrumpCard.Suit;
        ATurn = aStarts;
    }

    public IReadOnlyList<Card> HandOf(bool isA) => isA ? handA : handB;

    /// <summary>Hand position of a card, or -1 if that player is not holding it.</summary>
    public int SlotOf(bool isA, Card card)
    {
        var slots = isA ? slotsA : slotsB;

        for (int i = 0; i < slots.Length; i++)
            if (slots[i] == card) return i;

        return -1;
    }

    private void ClearSlot(bool isA, Card card)
    {
        var slots = isA ? slotsA : slotsB;

        for (int i = 0; i < slots.Length; i++)
            if (slots[i] == card) slots[i] = null;
    }

    /// <summary>Drawn cards land in the hole the played card left, matching the client.</summary>
    private void FillFreeSlot(bool isA, Card card)
    {
        var slots = isA ? slotsA : slotsB;

        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not null) continue;
            slots[i] = card;
            return;
        }
    }

    /// <summary>
    /// Plays a card. Following suit is deliberately not required — the single player game
    /// allows any card too; an off-suit answer simply cannot win the trick.
    /// </summary>
    public MoveResult Play(bool isA, Card card)
    {
        if (IsFinished)
            return new MoveResult(false, MoveError.GameOver, false, false, null, null);

        if (isA != ATurn)
            return new MoveResult(false, MoveError.NotYourTurn, false, false, null, null);

        var hand = isA ? handA : handB;

        //Read before removing: afterwards the card is gone from the mirror too.
        int slot = SlotOf(isA, card);

        if (!hand.Remove(card))
            return new MoveResult(false, MoveError.CardNotInHand, false, false, null, null);

        ClearSlot(isA, card);

        if (LeadCard is null)
        {
            LeadCard = card;
            LeadByA = isA;
            LeadSlot = slot;
            ATurn = !isA;
            return new MoveResult(true, MoveError.None, false, false, card, null, LeadSlot: slot);
        }

        var lead = LeadCard.Value;
        bool leadByA = LeadByA;
        int leadSlot = LeadSlot;
        bool leadWins = GameRules.LeadWins(lead, card, Trump);
        bool wonByA = leadWins ? leadByA : isA;

        (wonByA ? wonA : wonB).AddRange([lead, card]);

        LeadCard = null;
        LeadSlot = -1;
        TricksPlayed++;

        DrawAfterTrick(wonByA);

        // Winner of the trick leads the next one.
        ATurn = wonByA;

        return new MoveResult(true, MoveError.None, true, wonByA, lead, card, leadByA,
            LeadSlot: leadSlot, AnswerSlot: slot);
    }

    /// <summary>
    /// Winner draws first, then the loser. The face-up trump card is the very last card
    /// to leave the shoe.
    /// </summary>
    private void DrawAfterTrick(bool wonByA)
    {
        DrawOne(wonByA);
        DrawOne(!wonByA);
    }

    private void DrawOne(bool toA)
    {
        var hand = toA ? handA : handB;

        if (drawIndex < deck.Count)
        {
            hand.Add(deck[drawIndex]);
            FillFreeSlot(toA, deck[drawIndex]);
            drawIndex++;
            return;
        }

        if (!TrumpCardTaken)
        {
            hand.Add(TrumpCard);
            FillFreeSlot(toA, TrumpCard);
            TrumpCardTaken = true;
        }
    }

    /// <summary>
    /// Optional exchange: a player holding the seven of trumps may swap it for the
    /// face-up trump card when that card is a Three. Mirrors the single player rule.
    /// </summary>
    public bool CanSwapTrumpSeven(bool isA)
    {
        if (IsFinished || TrumpCardTaken) return false;
        if (TrumpCard.Rank != Rank.Three) return false;

        //Only the player about to lead may swap, and only before they have played: once a
        //card is on the table the trick is under way.
        if (ATurn != isA) return false;
        if (LeadCard is not null) return false;

        return HandOf(isA).Contains(new Card(Trump, Rank.Seven));
    }

    /// <summary>
    /// True when the player on turn has only one thing they can do, so waiting on them decides
    /// nothing: one card left in hand, and no exchange to weigh up first.
    ///
    /// Reached only in the last trick, and there twice — once for whoever leads it and once for
    /// whoever answers. Hands stay at three until the shoe runs dry, so a single card in hand
    /// cannot happen sooner.
    ///
    /// The exchange is ruled out rather than assumed away. It needs the trump card to still be
    /// face up, which by the last trick it never is; but "one card in hand" and "nothing left to
    /// decide" are the same statement only while that holds, and a rule that reads as the second
    /// should not quietly rest on the first.
    /// </summary>
    public bool MoveIsForced =>
        !IsFinished && HandOf(ATurn).Count == 1 && !CanSwapTrumpSeven(ATurn);

    /// <summary>
    /// Hand position the exchange used, and whose hand it was. There can only ever be one per
    /// match — the exchange needs the trump card to be a Three, and it stops being one the
    /// moment it happens — so this is not cleared once set.
    ///
    /// It has to be reported. A client matches its own hand by card, but the opponent's hand
    /// is drawn with stand-in cards and nothing but this says which slot the pair crossed
    /// over in. Guessing leaves the two mirrors of that hand a slot apart for the rest of the
    /// match, and from then on every position reported for it lands on the wrong card.
    /// </summary>
    public int TrumpSwapSlot { get; private set; } = -1;

    public MoveResult SwapTrumpSeven(bool isA)
    {
        if (!CanSwapTrumpSeven(isA))
            return new MoveResult(false, MoveError.SwapNotAllowed, false, false, null, null);

        var hand = isA ? handA : handB;
        var seven = new Card(Trump, Rank.Seven);

        //The card taken in exchange keeps the seven's place in the hand.
        int slot = SlotOf(isA, seven);

        hand.Remove(seven);
        hand.Add(TrumpCard);

        if (slot >= 0) (isA ? slotsA : slotsB)[slot] = TrumpCard;

        TrumpSwapSlot = slot;
        TrumpCard = seven;

        return new MoveResult(true, MoveError.None, false, false, null, null);
    }

    /// <summary>Card points for (A, B). The full deck is worth 240.</summary>
    public (int A, int B) Points() => (GameRules.TotalPoints(wonA), GameRules.TotalPoints(wonB));

    /// <summary>
    /// Card played on the owner's behalf when their timer runs out. Random rather than
    /// "worst card", so a player cannot benefit from deliberately timing out.
    /// </summary>
    public Card PickRandomFromHand(bool isA)
    {
        var hand = HandOf(isA);
        if (hand.Count == 0) throw new InvalidOperationException("El bos");

        return hand[System.Security.Cryptography.RandomNumberGenerator.GetInt32(hand.Count)];
    }
}
