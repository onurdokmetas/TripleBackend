namespace TripleBackend.Services;

/// <summary>
/// Decides when a player's seconds actually begin, and how many they get.
///
/// A move becomes legal the instant the previous one resolves, but the player cannot act
/// yet: their client is still sweeping the trick into the graveyard and dealing
/// replacements, and at the start of a match it is running the whole opening deal. Starting
/// the clock at the legal moment quietly ate several seconds of every turn. Guessing the
/// animation length server side and padding the deadline was not accurate either — the
/// opening deal and a trick sweep differ, and both depend on the device.
///
/// So the client reports when its board is playable and the clock starts there. Everything
/// here stays authoritative: the report can only ever shorten the turn, and a client that
/// never reports still runs out at the ceiling.
///
/// The one player who is not waited for is one who is away (see <see cref="Absence"/>): their
/// client is in the background or disconnected and will not report, so their clock starts the
/// moment the turn is theirs. Otherwise the opponent would sit through the ready ceiling on top
/// of the move itself, every time.
/// </summary>
public static class MoveClock
{
    /// <summary>
    /// The seconds this turn gets: <see cref="MatchFlowService.FirstMoveSeconds"/> for each
    /// player's first card of a hand, when they are still taking in what they were dealt, and
    /// <see cref="MatchFlowService.MoveSeconds"/> for every card after -- the user's rule.
    /// </summary>
    public static int SecondsFor(Match match) =>
        match.State.TricksPlayed == 0 ? MatchFlowService.FirstMoveSeconds : MatchFlowService.MoveSeconds;

    /// <summary>
    /// Opens a turn with the clock not yet running. The deadline set here is the ceiling:
    /// what an unreported turn falls back to. Started straight away for a player who is away.
    /// </summary>
    public static void BeginTurn(Match match, bool finished, DateTimeOffset now)
    {
        match.MoveSequence++;
        match.ClockStarted = false;
        match.MoveDeadline = finished
            ? DateTimeOffset.MaxValue
            : now.AddSeconds(SecondsFor(match) + MatchFlowService.ReadyGraceSeconds);

        if (!finished && match.IsAway(match.State.ATurn)) StartNow(match, now);
    }

    /// <summary>
    /// Starts the clock for a ready report. Returns false — changing nothing — when the
    /// report does not belong to this turn, does not come from the player on turn, arrives
    /// twice, or the match is over.
    /// </summary>
    public static bool TryStart(Match match, bool fromPlayerA, int moveSequence, DateTimeOffset now)
    {
        //A report from an earlier turn says nothing about this one.
        if (moveSequence != match.MoveSequence) return false;
        if (match.ClockStarted) return false;
        if (match.MoveDeadline == DateTimeOffset.MaxValue) return false;
        if (match.State.ATurn != fromPlayerA) return false;

        StartNow(match, now);
        return true;
    }

    /// <summary>
    /// Starts the clock now, without a report: the player on turn has just gone away. Does
    /// nothing if it is already running or the match is over.
    /// </summary>
    public static void StartForAbsent(Match match, DateTimeOffset now)
    {
        if (match.ClockStarted) return;
        if (match.MoveDeadline == DateTimeOffset.MaxValue) return;

        StartNow(match, now);
    }

    private static void StartNow(Match match, DateTimeOffset now)
    {
        //Never lengthens the turn. A client reporting late gets what is left of the
        //ceiling rather than a fresh count.
        var started = now.AddSeconds(SecondsFor(match));
        if (started < match.MoveDeadline) match.MoveDeadline = started;

        match.ClockStarted = true;
    }
}

/// <summary>
/// A player who has left the game without leaving the match: the app went to the background,
/// the phone slept, the connection dropped. The user's rule -- looking at a message and coming
/// back must not lose the match, and the match must not wait for them either:
///
/// - the game carries on; their turns run on the clock and play a random card when it runs out
///   (<see cref="MoveClock"/> starts their clock without waiting for a ready report);
/// - one absence of <see cref="SingleLimit"/>, or absences adding up to <see cref="TotalLimit"/>
///   in the same hand, is walking out, and loses the match like any other exit. The total is
///   there so that leaving for twenty-five seconds again and again cannot keep the opponent
///   waiting out the clock on every move.
///
/// All of it runs under the match lock. The limits are per hand: a new hand is a new Match.
/// </summary>
public static class Absence
{
    public static readonly TimeSpan SingleLimit = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan TotalLimit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Marks the player away from <paramref name="now"/>. False when they already were, so a
    /// background notice followed by the socket dropping counts one absence, from the first.
    /// </summary>
    public static bool MarkAway(Match match, bool isA, DateTimeOffset now)
    {
        if (match.IsAway(isA)) return false;

        if (isA) match.AwaySinceA = now; else match.AwaySinceB = now;

        if (match.State.ATurn == isA) MoveClock.StartForAbsent(match, now);
        return true;
    }

    /// <summary>Ends an absence and banks its length. False when they were not away.</summary>
    public static bool MarkBack(Match match, bool isA, DateTimeOffset now)
    {
        var since = isA ? match.AwaySinceA : match.AwaySinceB;
        if (since is null) return false;

        var length = now - since.Value;
        if (isA) { match.AwayTotalA += length; match.AwaySinceA = null; }
        else { match.AwayTotalB += length; match.AwaySinceB = null; }

        return true;
    }

    /// <summary>Whether this player has now been gone too long, this time or in all.</summary>
    public static bool Expired(Match match, bool isA, DateTimeOffset now)
    {
        var since = isA ? match.AwaySinceA : match.AwaySinceB;
        if (since is null) return false;

        var current = now - since.Value;
        var total = (isA ? match.AwayTotalA : match.AwayTotalB) + current;

        return current >= SingleLimit || total >= TotalLimit;
    }
}
