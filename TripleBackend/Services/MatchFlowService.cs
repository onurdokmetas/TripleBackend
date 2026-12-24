using Microsoft.AspNetCore.SignalR;
using TripleBackend.Game;
using TripleBackend.Hubs;

namespace TripleBackend.Services;

public sealed record CardDto(string Suit, int Rank)
{
    public static CardDto From(Card card) => new(card.Suit.ToString(), (int)card.Rank);

    public Card ToCard() => new(Enum.Parse<Suit>(Suit), (Rank)Rank);
}

/// <summary>
/// What one player is allowed to see. The opponent's hand is reduced to a count; the
/// undealt shoe never appears at all.
/// </summary>
public sealed record PlayerView(
    string MatchId,
    CardDto[] YourHand,
    int OpponentHandCount,
    CardDto TrumpCard,
    string Trump,
    bool TrumpCardTaken,
    bool YourTurn,
    CardDto? LeadCard,
    bool LeadPlayedByYou,
    /// <summary>Hand position the lead card was played from, -1 when the table is empty.
    /// Only a position, never the opponent's cards.</summary>
    int LeadFromSlot,
    int CardsLeftInShoe,
    int YourPoints,
    int OpponentPoints,
    int TricksPlayed,
    bool CanSwapTrumpSeven,
    DateTimeOffset? MoveDeadline,
    int MoveSeconds,
    /// <summary>False while the board is still animating and the clock has not started.
    /// The counter should stay hidden until it turns true, otherwise it shows the ceiling
    /// rather than the fifteen seconds the player actually gets.</summary>
    bool ClockRunning,
    /// <summary>Turn this view belongs to; echoed back with the ready signal.</summary>
    int MoveSequence,
    bool Finished,
    CardDto? LastTrickLead,
    CardDto? LastTrickAnswer,
    bool LastTrickLeadWasYours,
    bool LastTrickWonByYou,
    int LastTrickLeadFromSlot,
    int LastTrickAnswerFromSlot,
    /// <summary>Hand position the trump seven exchange used, -1 until one happens. In the
    /// hand of whoever made it: a client knows whether that was itself, and only needs this
    /// when it was the opponent, whose hand it draws with stand-in cards.</summary>
    int TrumpSwapFromSlot);

public sealed record MatchEnded(
    string MatchId,
    int YourPoints,
    int OpponentPoints,
    /// <summary>win | loss | draw — this hand, on card points.</summary>
    string Result,
    /// <summary>completed | forfeit</summary>
    string Reason,
    /// <summary>Games won across the series so far, this hand included.</summary>
    int GamesYou,
    int GamesOpponent,
    /// <summary>
    /// True when the series is finished and there is nothing left to play: someone reached
    /// five, or it ended out of turn. The rematch button has no meaning past this.
    /// </summary>
    bool SeriesOver,
    /// <summary>win | loss | draw for the series, null while it is still running.</summary>
    string? SeriesResult);

public interface IMatchFlowService
{
    Task StartAsync(Match match);
    Task<MoveError> PlayAsync(Match match, Guid userId, Card card);
    Task<bool> SwapTrumpSevenAsync(Match match, Guid userId);
    Task ReadyAsync(Match match, Guid userId, int moveSequence);
    Task ApplyTimeoutAsync(Match match);
    Task ForfeitAsync(Match match, Guid leaverId);

    /// <summary>
    /// The player's app went to the background or their connection dropped: they are away from
    /// now, and their turns run without waiting for them. See <see cref="Absence"/>.
    /// </summary>
    Task AwayAsync(Match match, Guid userId);

    /// <summary>
    /// The player is back, on <paramref name="connectionId"/> -- a new one if the old one
    /// dropped. Binds them to it, ends the absence and sends both sides the board as it now is.
    /// False when the match is already over.
    /// </summary>
    Task<bool> ResumeAsync(Match match, Guid userId, string connectionId);

    /// <summary>Forfeits for whoever has been away too long. Called by the sweep.</summary>
    Task CheckAbsenceAsync(Match match, DateTimeOffset now);

    /// <summary>
    /// The result this player was sent for that match, if it went out in the last few minutes.
    /// For a player who comes back to find the match finished while they were away: the result
    /// was sent to a connection that no longer exists.
    /// </summary>
    MatchEnded? RecentResultFor(Guid userId, string matchId);

    /// <summary>
    /// Ends a series and settles it. The single exit: four different things finish a series —
    /// reaching five, nobody asking for another hand, a deliberate exit, a dropped socket —
    /// and each has to rate the players exactly once. Safe to call twice.
    /// </summary>
    Task CloseSeriesAsync(Series series, SeriesEndReason reason, Guid? leaverId = null);
}

public sealed class MatchFlowService(
    IHubContext<GameHub> hub,
    IMatchmakingService matchmaking,
    IRematchService rematch,
    ILogger<MatchFlowService> logger,
    ISeriesRatingService? ratings = null,
    IAfterMatchChat? afterChat = null) : IMatchFlowService
{
    /// <summary>
    /// Seconds a player has to make a move before a random card is played. Ten, the user's
    /// rule, except for each player's first card of a hand, which gets
    /// <see cref="FirstMoveSeconds"/> -- see MoveClock.SecondsFor. Fifteen everywhere until then.
    /// </summary>
    public const int MoveSeconds = 10;
    public const int FirstMoveSeconds = 15;

    //How long a result is kept for a player who was away when it was sent. Long enough to cover
    //any absence the match allows and then some; nothing needs it after that.
    private static readonly TimeSpan ResultKeptFor = TimeSpan.FromMinutes(10);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (MatchEnded Result, DateTimeOffset At)>
        recentResults = new();

    /// <summary>
    /// Ceiling on how long the clock waits for the player's client to finish animating and
    /// report ready. Guessing the animation length and adding it to every deadline was
    /// never accurate — the opening deal and a trick sweep take different times, and both
    /// depend on the device. So the client says when it can actually play and the clock
    /// starts then; this only bounds a client that stays silent, whether it crashed or is
    /// stalling on purpose. Generous enough that no honest client ever reaches it.
    /// </summary>
    public const int ReadyGraceSeconds = 12;

    public async Task StartAsync(Match match)
    {
        lock (match.Gate)
        {
            BeginTurn(match, finished: false);
        }

        await BroadcastAsync(match);
    }

    public async Task<MoveError> PlayAsync(Match match, Guid userId, Card card)
    {
        MoveResult result;
        bool finished;

        lock (match.Gate)
        {
            bool isA = match.IsPlayerA(userId);
            result = match.State.Play(isA, card);

            if (!result.Accepted) return result.Error;

            RecordTrick(match, result);

            finished = match.State.IsFinished;
            BeginTurn(match, finished);
        }

        await AfterMoveAsync(match, finished);
        return MoveError.None;
    }

    /// <summary>Caller must hold the match lock.</summary>
    private static void BeginTurn(Match match, bool finished) =>
        MoveClock.BeginTurn(match, finished, DateTimeOffset.UtcNow);

    /// <summary>
    /// The player on turn reports that their board has finished animating and the move is
    /// theirs to make. That is the moment the fifteen seconds start.
    /// </summary>
    public async Task ReadyAsync(Match match, Guid userId, int moveSequence)
    {
        bool started;
        Card? forced = null;
        bool finished = false;

        lock (match.Gate)
        {
            started = MoveClock.TryStart(match, match.IsPlayerA(userId), moveSequence, DateTimeOffset.UtcNow);

            //Their board is ready and there is nothing on it to decide: one card in hand and no
            //exchange to consider, which is the last trick. Running the fifteen seconds down
            //would only ask the player to confirm the single move available to them, and then
            //play it for them anyway. So it is played here instead, by the same code the clock
            //would have used. Hooked to the ready report rather than to the move becoming legal
            //because the board is still sweeping the previous trick until then: the card has to
            //go out of a hand the player can already see.
            if (started && match.State.MoveIsForced) forced = PlayOnBehalf(match, out finished);
        }

        //Nothing changed, so nothing to tell the clients about.
        if (!started) return;

        if (forced is not null)
        {
            logger.LogInformation("Match {MatchId}: forced move played {Card}", match.Id, forced);
            await AfterMoveAsync(match, finished);
            return;
        }

        await BroadcastAsync(match);
    }

    /// <summary>
    /// Plays for the player on turn and returns the card, or null when the state refused it.
    /// Caller must hold the match lock.
    ///
    /// Shared between the turn running out and there being nothing to decide. The two differ
    /// only in why nobody chose the card: everything after that — the trick record, whether the
    /// match is over, opening the next turn — has to happen identically, and a second copy of it
    /// is a second place for the two to drift apart.
    /// </summary>
    private static Card? PlayOnBehalf(Match match, out bool finished)
    {
        finished = match.State.IsFinished;
        if (finished) return null;

        bool isA = match.State.ATurn;
        var card = match.State.PickRandomFromHand(isA);

        var result = match.State.Play(isA, card);
        if (!result.Accepted) return null;

        RecordTrick(match, result);

        finished = match.State.IsFinished;
        BeginTurn(match, finished);

        return card;
    }

    /// <summary>Caller must hold the match lock.</summary>
    private static void RecordTrick(Match match, MoveResult result)
    {
        if (!result.TrickCompleted) return;

        match.LastTrickLead = result.LeadCard;
        match.LastTrickAnswer = result.AnswerCard;
        match.LastTrickWonByA = result.TrickWonByA;
        match.LastTrickLeadByA = result.LeadWasByA;
        match.LastTrickLeadSlot = result.LeadSlot;
        match.LastTrickAnswerSlot = result.AnswerSlot;
    }

    public async Task<bool> SwapTrumpSevenAsync(Match match, Guid userId)
    {
        lock (match.Gate)
        {
            bool isA = match.IsPlayerA(userId);
            // Swapping is not a move, so it must not reset the clock; otherwise a player
            // could stall indefinitely by swapping back and forth.
            if (!match.State.SwapTrumpSeven(isA).Accepted) return false;
        }

        await BroadcastAsync(match);
        return true;
    }

    public async Task ApplyTimeoutAsync(Match match)
    {
        bool finished;
        Card? played;

        lock (match.Gate)
        {
            // Re-check inside the lock: the player may have moved between the sweep
            // spotting the deadline and this call acquiring the lock.
            if (DateTimeOffset.UtcNow < match.MoveDeadline) return;

            played = PlayOnBehalf(match, out finished);
            if (played is null) return;
        }

        logger.LogInformation("Match {MatchId}: timeout played {Card}", match.Id, played);

        await AfterMoveAsync(match, finished);
    }

    /// <summary>
    /// Ends a match because one side walked away: the socket dropped, the app was closed,
    /// the player quit. Whoever left loses, whatever the score was — see
    /// <see cref="MatchOutcome.ForForfeit"/>. Safe to call on a match that has already
    /// ended; the result only ever goes out once.
    /// </summary>
    public async Task ForfeitAsync(Match match, Guid leaverId)
    {
        int pointsA, pointsB;

        lock (match.Gate)
        {
            if (match.ResultSent) return;
            match.ResultSent = true;

            // Stops the sweep playing a card into a match nobody is left to answer. The
            // match is normally out of the matchmaking table by now, but the sweep may be
            // iterating a snapshot taken a moment earlier that still holds it.
            match.MoveDeadline = DateTimeOffset.MaxValue;

            (pointsA, pointsB) = match.State.Points();
        }

        matchmaking.EndMatch(match);

        bool leaverIsA = match.IsPlayerA(leaverId);

        var series = match.Series;

        // The abandoned hand scores nothing — it was never played out — but the games already
        // banked still travel, so the end screen shows the series as it stood.
        int gamesA, gamesB;
        lock (series.Gate)
        {
            bool aIsSeriesA = series.IsPlayerA(match.PlayerA.UserId);
            gamesA = aIsSeriesA ? series.GamesA : series.GamesB;
            gamesB = aIsSeriesA ? series.GamesB : series.GamesA;
        }

        // Walking out loses the series however the games stood, for the reason it loses the
        // hand: otherwise a player four games down closes the app and pays nothing.
        string seriesForA = series.ResultForA(SeriesEndReason.Forfeit, leaverId);
        bool matchAIsSeriesA = series.IsPlayerA(match.PlayerA.UserId);

        // The leaver's socket is usually gone already, which makes their send a no-op.
        // It is still worth making: a deliberate quit leaves the client listening, and it
        // should see the loss rather than slide back to the menu as if nothing happened.
        await SendEndAsync(match.PlayerA, match, pointsA, pointsB,
            MatchOutcome.ForForfeit(leaverIsA), MatchEndReason.Forfeit,
            gamesA, gamesB, true, matchAIsSeriesA ? seriesForA : Mirror(seriesForA));
        await SendEndAsync(match.PlayerB, match, pointsB, pointsA,
            MatchOutcome.ForForfeit(!leaverIsA), MatchEndReason.Forfeit,
            gamesB, gamesA, true, matchAIsSeriesA ? Mirror(seriesForA) : seriesForA);

        logger.LogInformation("Match {MatchId} forfeited by {Leaver}: A={A} B={B}",
            match.Id, match.PlayerFor(leaverIsA).Email, pointsA, pointsB);

        await CloseSeriesAsync(series, SeriesEndReason.Forfeit, leaverId);
    }

    public async Task AwayAsync(Match match, Guid userId)
    {
        bool clockChanged;

        lock (match.Gate)
        {
            if (match.ResultSent) return;

            bool isA = match.IsPlayerA(userId);
            bool wasRunning = match.ClockStarted;

            if (!Absence.MarkAway(match, isA, DateTimeOffset.UtcNow)) return;

            clockChanged = !wasRunning && match.ClockStarted;
        }

        logger.LogInformation("Match {MatchId}: {User} is away", match.Id, userId);

        // Their clock started just now: the opponent's counter has to start with it.
        if (clockChanged) await BroadcastAsync(match);
    }

    public async Task<bool> ResumeAsync(Match match, Guid userId, string connectionId)
    {
        TimeSpan total;

        lock (match.Gate)
        {
            if (match.ResultSent) return false;

            bool isA = match.IsPlayerA(userId);

            if (isA) match.PlayerA = match.PlayerA with { ConnectionId = connectionId };
            else match.PlayerB = match.PlayerB with { ConnectionId = connectionId };

            Absence.MarkBack(match, isA, DateTimeOffset.UtcNow);
            total = isA ? match.AwayTotalA : match.AwayTotalB;
        }

        logger.LogInformation("Match {MatchId}: {User} is back, away {Seconds:0.0}s in all",
            match.Id, userId, total.TotalSeconds);

        // Both of them: the one coming back needs the board, and resending to the other is
        // harmless -- a view identical to the last one animates nothing.
        await BroadcastAsync(match);
        return true;
    }

    public async Task CheckAbsenceAsync(Match match, DateTimeOffset now)
    {
        Guid? leaver = null;

        lock (match.Gate)
        {
            if (match.ResultSent) return;

            if (Absence.Expired(match, true, now)) leaver = match.PlayerA.UserId;
            else if (Absence.Expired(match, false, now)) leaver = match.PlayerB.UserId;
        }

        if (leaver is null) return;

        logger.LogInformation("Match {MatchId}: {User} was away too long, forfeiting", match.Id, leaver);
        await ForfeitAsync(match, leaver.Value);
    }

    public MatchEnded? RecentResultFor(Guid userId, string matchId)
    {
        if (!recentResults.TryGetValue(userId, out var kept)) return null;
        if (DateTimeOffset.UtcNow - kept.At > ResultKeptFor) return null;

        return kept.Result.MatchId == matchId ? kept.Result : null;
    }

    private async Task AfterMoveAsync(Match match, bool finished)
    {
        await BroadcastAsync(match);

        if (!finished) return;

        var (a, b) = match.State.Points();

        lock (match.Gate)
        {
            // A forfeit may have ended this match already — the last move and a
            // disconnect can land together. Two results would tell one client it both
            // won and lost.
            if (match.ResultSent) return;
            match.ResultSent = true;
        }

        matchmaking.EndMatch(match);

        var series = match.Series;
        int gamesA, gamesB;
        bool seriesOver;

        lock (series.Gate)
        {
            // Matched by identity rather than position: the series keeps its own idea of who
            // A is, and nothing guarantees a later hand deals them the same seat.
            bool aIsSeriesA = series.IsPlayerA(match.PlayerA.UserId);

            series.AddHand(aIsSeriesA ? a : b, aIsSeriesA ? b : a);

            gamesA = aIsSeriesA ? series.GamesA : series.GamesB;
            gamesB = aIsSeriesA ? series.GamesB : series.GamesA;
            seriesOver = series.IsOver;
        }

        // Only while there is something left to play. Reaching five ends it, and offering a
        // rematch there would promise a hand that cannot be played.
        if (!seriesOver)
        {
            // Opened before the result goes out, so a player who taps rematch the instant the
            // end screen appears finds the pair already there.
            rematch.Open(match);
        }

        // Whether or not the series goes on: the end of a series is when two players are most
        // likely to want a last word. Before the result for the same reason as the rematch.
        // Absent in the flow tests, like the ratings.
        afterChat?.Open(match);

        string? seriesResultA = seriesOver ? series.ResultForA(SeriesEndReason.Reached) : null;
        string? seriesResultB = seriesOver ? Mirror(seriesResultA!) : null;

        bool matchAIsSeriesA = series.IsPlayerA(match.PlayerA.UserId);

        await SendEndAsync(match.PlayerA, match, a, b,
            MatchOutcome.FromPoints(a, b), MatchEndReason.Completed,
            gamesA, gamesB, seriesOver, matchAIsSeriesA ? seriesResultA : seriesResultB);
        await SendEndAsync(match.PlayerB, match, b, a,
            MatchOutcome.FromPoints(b, a), MatchEndReason.Completed,
            gamesB, gamesA, seriesOver, matchAIsSeriesA ? seriesResultB : seriesResultA);

        logger.LogInformation("Match {MatchId} finished: A={A} B={B}, series {SeriesId} at {GamesA}-{GamesB}",
            match.Id, a, b, series.Id, gamesA, gamesB);

        if (seriesOver) await CloseSeriesAsync(series, SeriesEndReason.Reached);
    }

    /// <summary>The same result seen from the other side of the table.</summary>
    private static string Mirror(string result) => result switch
    {
        MatchOutcome.Win => MatchOutcome.Loss,
        MatchOutcome.Loss => MatchOutcome.Win,
        _ => MatchOutcome.Draw
    };

    public async Task CloseSeriesAsync(Series series, SeriesEndReason reason, Guid? leaverId = null)
    {
        lock (series.Gate)
        {
            // Reached from four directions, two of which can fire in the same instant: the
            // last trick resolving and a socket dropping. Rating twice would count one series
            // as two.
            if (series.Closed) return;
            series.Closed = true;
        }

        logger.LogInformation(
            "Series {SeriesId} closed ({Reason}): {GamesA}-{GamesB} over {Hands} hand(s), A={Result}",
            series.Id, reason, series.GamesA, series.GamesB, series.HandsPlayed,
            series.ResultForA(reason, leaverId));

        // Absent in the tests that exercise the flow without a database. Live it is always
        // wired up.
        if (ratings is null) return;

        try
        {
            await ratings.RecordAsync(series, reason, leaverId);
        }
        catch (Exception ex)
        {
            // A rating that could not be written must not take the hub down with it: the
            // players are already looking at their result and the match is over either way.
            // The series is lost rather than half-applied, which the row being written in one
            // SaveChanges guarantees.
            logger.LogError(ex, "Series {SeriesId} could not be rated", series.Id);
        }
    }

    private Task SendEndAsync(
        MatchPlayer player, Match match, int yours, int theirs, string result, MatchEndReason reason,
        int gamesYou, int gamesOpponent, bool seriesOver, string? seriesResult)
    {
        var ended = new MatchEnded(match.Id.ToString(), yours, theirs, result, MatchOutcome.Wire(reason),
            gamesYou, gamesOpponent, seriesOver, seriesResult);

        // Kept for a player who is away as this goes out -- see RecentResultFor.
        recentResults[player.UserId] = (ended, DateTimeOffset.UtcNow);

        return hub.Clients.Client(player.ConnectionId).SendAsync("MatchEnded", ended);
    }

    private async Task BroadcastAsync(Match match)
    {
        PlayerView viewA, viewB;

        lock (match.Gate)
        {
            viewA = BuildView(match, isA: true);
            viewB = BuildView(match, isA: false);
        }

        await hub.Clients.Client(match.PlayerA.ConnectionId).SendAsync("GameState", viewA);
        await hub.Clients.Client(match.PlayerB.ConnectionId).SendAsync("GameState", viewB);
    }

    /// <summary>Caller must hold the match lock.</summary>
    private static PlayerView BuildView(Match match, bool isA)
    {
        var state = match.State;
        var (pointsA, pointsB) = state.Points();

        return new PlayerView(
            MatchId: match.Id.ToString(),
            YourHand: state.HandOf(isA).Select(CardDto.From).ToArray(),
            OpponentHandCount: state.HandOf(!isA).Count,
            TrumpCard: CardDto.From(state.TrumpCard),
            Trump: state.Trump.ToString(),
            TrumpCardTaken: state.TrumpCardTaken,
            YourTurn: state.ATurn == isA,
            LeadCard: state.LeadCard is null ? null : CardDto.From(state.LeadCard.Value),
            LeadPlayedByYou: state.LeadCard is not null && state.LeadByA == isA,
            LeadFromSlot: state.LeadSlot,
            CardsLeftInShoe: state.CardsLeftInShoe,
            YourPoints: isA ? pointsA : pointsB,
            OpponentPoints: isA ? pointsB : pointsA,
            TricksPlayed: state.TricksPlayed,
            CanSwapTrumpSeven: state.CanSwapTrumpSeven(isA),
            MoveDeadline: match.MoveDeadline == DateTimeOffset.MaxValue ? null : match.MoveDeadline,
            MoveSeconds: MoveClock.SecondsFor(match),
            ClockRunning: match.ClockStarted,
            MoveSequence: match.MoveSequence,
            Finished: state.IsFinished,
            LastTrickLead: match.LastTrickLead is null ? null : CardDto.From(match.LastTrickLead.Value),
            LastTrickAnswer: match.LastTrickAnswer is null ? null : CardDto.From(match.LastTrickAnswer.Value),
            LastTrickLeadWasYours: match.LastTrickLeadByA == isA,
            LastTrickWonByYou: match.LastTrickWonByA == isA,
            LastTrickLeadFromSlot: match.LastTrickLeadSlot,
            LastTrickAnswerFromSlot: match.LastTrickAnswerSlot,
            TrumpSwapFromSlot: state.TrumpSwapSlot);
    }
}
