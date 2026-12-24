using TripleBackend.Game;

namespace TripleBackend.Services;

/// <summary>
/// A player in the queue or in a match. <paramref name="DisplayName"/> is Google's "name"
/// claim, carried through so the opponent's screen can show who they are playing; it is empty
/// when Google gave us no name, and for the dev sign-in used in the editor.
/// </summary>
public sealed record MatchPlayer(Guid UserId, string Email, string ConnectionId, string DisplayName = "")
{
    /// <summary>
    /// Everyone this player should not be paired with: whoever they have blocked, and whoever
    /// has blocked them.
    ///
    /// Carried on the player rather than asked per candidate. Pairing happens inside the queue
    /// lock, which is synchronous and holds every waiting player, so a database round trip in
    /// there would stall the lot. Read once on joining and travels along.
    ///
    /// Null when nobody was read, which is every test and every path that does not go through
    /// the hub. Treated as empty.
    /// </summary>
    public HashSet<Guid>? Avoid { get; init; }
}

public sealed class Match
{
    public required Guid Id { get; init; }
    //Settable for one reason: a player who comes back after the connection dropped is on a
    //new connection, and everything that talks to them reads it from here. Only
    //MatchFlowService.ResumeAsync writes them, under Gate.
    public required MatchPlayer PlayerA { get; set; }
    public required MatchPlayer PlayerB { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// The first hand of a series is a coin flip, not queue order: the first move carries an
    /// advantage and tying it to waiting time would systematically favour whoever queued
    /// earlier. Every hand after that goes to the other player (<see cref="Series.LastStarterUserId"/>).
    /// </summary>
    public required bool PlayerAStarts { get; init; }

    public bool StartsFirst(Guid userId) =>
        PlayerA.UserId == userId ? PlayerAStarts : !PlayerAStarts;

    /// <summary>Authoritative game. Only ever touched while holding <see cref="Gate"/>.</summary>
    public required GameState State { get; init; }

    /// <summary>
    /// The series this hand belongs to. A hand is thrown away when it ends and a rematch builds
    /// a new one, so this is the only thing that carries across: the running game score, and
    /// what the rating is eventually attached to.
    /// </summary>
    public required Series Series { get; init; }

    /// <summary>
    /// When the player on turn runs out of time. Read by the timeout service and reset
    /// after every accepted move.
    ///
    /// Starts at MaxValue -- no deadline -- and gets its first real one when the match starts.
    /// It used to start at the default, the year 1, and the match is in the table the sweep
    /// reads from the moment it is made, while starting it still has a round of awaits to go
    /// through (MatchFound to both, relations, blocks, reports). A sweep landing in between saw
    /// a deadline two thousand years gone and played the first card itself: 6 of 69 matches on
    /// the test server in September opened with a card nobody chose.
    /// </summary>
    public DateTimeOffset MoveDeadline { get; set; } = DateTimeOffset.MaxValue;

    //The clock does not start when the move becomes legal, it starts when the player on
    //turn can actually act: their client is still sweeping the trick away and dealing
    //replacements. Until they report ready, MoveDeadline holds a ceiling that caps how
    //long a silent or stalling client can stretch the turn.
    public bool ClockStarted { get; set; }

    //Identifies the turn a ready signal belongs to, so a late report from the previous
    //turn cannot restart the clock on this one.
    public int MoveSequence { get; set; }

    /// <summary>
    /// Serialises a player's move against the timeout service firing at the same moment;
    /// without it both could play a card for the same turn.
    /// </summary>
    public Lock Gate { get; } = new();

    //A match ends exactly once. The last trick resolving and a player dropping the
    //connection can happen in the same instant, and each on its own would send a result:
    //one client would be told it won and then that it lost. Set under Gate.
    public bool ResultSent { get; set; }

    //Last completed trick. Without this the answering card never appears in any view:
    //the game state clears LeadCard the moment the trick resolves, so the client would
    //have no chance to animate the second card onto the table.
    public Card? LastTrickLead { get; set; }
    public Card? LastTrickAnswer { get; set; }
    public bool LastTrickLeadByA { get; set; }
    public bool LastTrickWonByA { get; set; }

    //Hand positions those two cards came from, so the client animates them out of the
    //right slot instead of guessing.
    public int LastTrickLeadSlot { get; set; } = -1;
    public int LastTrickAnswerSlot { get; set; } = -1;

    //How many board-drift reports the clients have sent for this match. A field rather than a
    //property so it can be counted with Interlocked: the reports arrive off the hub, outside
    //Gate, and all that is asked of the count is a bound. Once a build is in players' hands
    //the code sending them is beyond our reach, so it must not be able to fill the journal.
    public int DriftReports;

    //When each player last said something, in ticks, for the interval SendChat holds them to.
    //Fields rather than properties so they can be read and swapped with Interlocked: chat
    //arrives off the hub outside Gate, and all that is asked of them is a bound.
    public long LastChatA;
    public long LastChatB;

    //The chat switch is NOT here. It lives on Series -- see Series.ChatOff. A Match is one
    //hand and the next hand is a brand new object, so a switch kept here came back on with
    //the second game of a series. That is exactly what happened, and the fix was to move it
    //one level up rather than to reset it more carefully.

    //Who is away, since when, and how long they have been away before in this hand. See
    //Absence; written only under Gate.
    public DateTimeOffset? AwaySinceA { get; set; }
    public DateTimeOffset? AwaySinceB { get; set; }
    public TimeSpan AwayTotalA { get; set; }
    public TimeSpan AwayTotalB { get; set; }

    public bool IsAway(bool isA) => (isA ? AwaySinceA : AwaySinceB) is not null;

    public bool IsPlayerA(Guid userId) => PlayerA.UserId == userId;

    public MatchPlayer PlayerFor(bool isA) => isA ? PlayerA : PlayerB;

    /// <summary>SignalR group name carrying both players.</summary>
    public string GroupName => "match:" + Id;

    public MatchPlayer Opponent(Guid userId) => PlayerA.UserId == userId ? PlayerB : PlayerA;

    public bool Contains(Guid userId) => PlayerA.UserId == userId || PlayerB.UserId == userId;
}

public enum JoinQueueOutcome
{
    Queued,
    AlreadyQueued,
    AlreadyInMatch
}

public sealed record JoinQueueResult(JoinQueueOutcome Outcome, int Position, Match? Match);

public interface IMatchmakingService
{
    JoinQueueResult Join(MatchPlayer player);
    bool Leave(Guid userId);

    /// <summary>
    /// Takes the player out of the queue if <paramref name="connectionId"/> is the connection
    /// they queued on, and returns the match they are in, if any.
    /// </summary>
    Match? HandleDisconnect(Guid userId, string connectionId);

    Match? FindMatchFor(Guid userId);

    /// <summary>
    /// Pairs two players who already found each other — a rematch. Goes through the same
    /// construction as the queue so who leads, the fresh shoe and the bookkeeping cannot
    /// drift apart between the two ways a match can start.
    ///
    /// Passing the previous <paramref name="series"/> continues it; leaving it out opens a new
    /// one. A rematch is the same series carrying on, which is what makes the game score add up
    /// across hands.
    /// </summary>
    Match CreateMatch(MatchPlayer first, MatchPlayer second, Series? series = null);

    /// <summary>
    /// Pairs whoever has been kept waiting only by a block, once the grace period is up. Called
    /// by the queue sweep; Join never makes such a pair itself. Returns the matches made, which
    /// the caller still has to start -- this only builds them.
    /// </summary>
    IReadOnlyList<Match> PairWaiting();

    int QueueLength { get; }

    /// <summary>Snapshot of live matches, for the move timeout sweep.</summary>
    IReadOnlyList<Match> ActiveMatches();

    /// <summary>Removes a finished match so it stops being swept.</summary>
    void EndMatch(Match match);
}

/// <summary>
/// Strict first-in-first-out queue: whoever waited longest is paired first. A single
/// lock guards both the queue and the match table, which is fine at this scale and
/// removes any chance of two threads pairing the same player twice.
/// </summary>
public sealed class MatchmakingService(ILogger<MatchmakingService> logger, TimeProvider? time = null)
    : IMatchmakingService
{
    /// <summary>
    /// How long two players who are kept apart by a block wait for somebody else before they
    /// are paired anyway. The user's number: 15 or 20 was too long to sit on a waiting screen.
    /// </summary>
    public static readonly TimeSpan BlockedPairGrace = TimeSpan.FromSeconds(10);

    //A waiting player and when they started waiting. The time is what the grace period is
    //measured from, and it is kept across a reconnect for the same reason the place is.
    private readonly record struct Waiting(MatchPlayer Player, DateTimeOffset Since);

    private readonly List<Waiting> queue = [];
    private readonly Dictionary<Guid, Match> matchesByUser = [];
    private readonly Lock gate = new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    public int QueueLength
    {
        get { lock (gate) return queue.Count; }
    }

    public JoinQueueResult Join(MatchPlayer player)
    {
        lock (gate)
        {
            if (matchesByUser.TryGetValue(player.UserId, out var existing))
                return new JoinQueueResult(JoinQueueOutcome.AlreadyInMatch, 0, existing);

            int index = queue.FindIndex(w => w.Player.UserId == player.UserId);
            if (index >= 0)
            {
                // Refresh the connection id but keep the original place in line, so a
                // reconnect does not cost the player their waiting time.
                queue[index] = queue[index] with { Player = player };
                logger.LogInformation("Queue: {Email} queued again, still at {Position}", player.Email, index + 1);
                return new JoinQueueResult(JoinQueueOutcome.AlreadyQueued, index + 1, null);
            }

            // FIFO, with one soft exception: a block. The newcomer takes whoever has waited
            // longest among those they are not kept apart from; if everyone waiting is someone
            // they blocked or who blocked them, they wait too.
            //
            // Soft on purpose, which is PairWaiting's half: a hard rule would hold a player back
            // until an acceptable opponent turned up, and in a pool this size that can mean
            // nobody all evening -- one block would cost a player the game. So a blocked pair
            // waits BlockedPairGrace for somebody else and is then paired anyway, with chat
            // closed from the first hand (see MatchStarter), which is what the block was for.
            //
            // Only the newcomer is paired here. Everyone already waiting was left there because
            // their only candidates were blocked, and the newcomer is the one thing that has
            // changed -- so a clean pair can only involve them.
            int partner = -1;
            for (int i = 0; i < queue.Count; i++)
            {
                if (!Avoiding(queue[i].Player, player)) { partner = i; break; }
            }

            if (partner < 0)
            {
                queue.Add(new Waiting(player, clock.GetUtcNow()));
                logger.LogInformation("Queue: {Email} waiting at {Position}", player.Email, queue.Count);
                return new JoinQueueResult(JoinQueueOutcome.Queued, queue.Count, null);
            }

            var first = queue[partner].Player;
            queue.RemoveAt(partner);

            return new JoinQueueResult(JoinQueueOutcome.Queued, 0, CreateMatchLocked(first, player));
        }
    }

    public IReadOnlyList<Match> PairWaiting()
    {
        lock (gate)
        {
            var made = new List<Match>();
            var now = clock.GetUtcNow();

            // Repeated until nothing pairs, because pairing two takes them out of everyone
            // else's way. In practice the queue holds two or three.
            while (TryPairBlockedLocked(now, made)) { }

            return made;
        }
    }

    /// <summary>
    /// Pairs the longest-waiting pair that is kept apart only by a block and has sat out the
    /// grace period. Caller must hold the queue lock.
    ///
    /// Grace is counted from when the two could first have been paired -- the later of the two
    /// arrivals -- not from either one's own arrival. Someone who has waited a minute should not
    /// be handed a player they blocked the instant that player shows up.
    /// </summary>
    private bool TryPairBlockedLocked(DateTimeOffset now, List<Match> made)
    {
        for (int i = 0; i < queue.Count; i++)
        {
            for (int j = i + 1; j < queue.Count; j++)
            {
                var a = queue[i];
                var b = queue[j];

                var since = a.Since > b.Since ? a.Since : b.Since;
                bool blocked = Avoiding(a.Player, b.Player);

                // A clean pair is not expected here -- Join never leaves one waiting -- but if
                // one ever is, it goes at once rather than sitting out a grace it has no reason
                // for.
                if (blocked && now - since < BlockedPairGrace) continue;

                // Higher index first, so removing the first does not shift the second.
                queue.RemoveAt(j);
                queue.RemoveAt(i);

                if (blocked)
                {
                    logger.LogInformation("Blocked pair {A} and {B} paired after {Seconds:F0}s: nobody else came",
                        a.Player.Email, b.Player.Email, (now - since).TotalSeconds);
                }

                made.Add(CreateMatchLocked(a.Player, b.Player));
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when either of them should be kept away from the other.
    ///
    /// Both sides are asked even though each player's set already carries both directions: one
    /// of the two may have joined the queue before the block was made, and the set travels with
    /// them from that moment. Asking the other side costs nothing and catches it.
    /// </summary>
    private static bool Avoiding(MatchPlayer a, MatchPlayer b) =>
        (a.Avoid?.Contains(b.UserId) ?? false) || (b.Avoid?.Contains(a.UserId) ?? false);

    public Match CreateMatch(MatchPlayer first, MatchPlayer second, Series? series = null)
    {
        lock (gate)
        {
            return CreateMatchLocked(first, second, series);
        }
    }

    /// <summary>Caller must hold the queue lock.</summary>
    private Match CreateMatchLocked(MatchPlayer first, MatchPlayer second, Series? series = null)
    {
        // A series' first hand is a coin flip; after that the lead passes to whoever did not
        // have it last time. Asked by user rather than by side, because a rematch is free to
        // hand the two players in either order.
        bool playerAStarts = series?.LastStarterUserId is Guid lastStarter
            ? first.UserId != lastStarter
            : Random.Shared.Next(2) == 0;

        // A rematch carries its series through; anything else starts one. Opened here rather
        // than at the hub so all three ways into a match — queue, rematch, invite — get one
        // without any of them having to remember to.
        bool continuing = series is not null;
        series ??= Series.Open(first.UserId, second.UserId);
        series.LastStarterUserId = playerAStarts ? first.UserId : second.UserId;

        var match = new Match
        {
            Id = Guid.CreateVersion7(),
            PlayerA = first,
            PlayerB = second,
            CreatedAt = DateTimeOffset.UtcNow,
            PlayerAStarts = playerAStarts,
            State = new GameState(playerAStarts),
            Series = series
        };

        matchesByUser[first.UserId] = match;
        matchesByUser[second.UserId] = match;

        if (continuing)
        {
            logger.LogInformation("Match {MatchId} created for {A} and {B}, series {SeriesId} at {GamesA}-{GamesB}",
                match.Id, first.Email, second.Email, series.Id, series.GamesA, series.GamesB);
        }
        else
        {
            logger.LogInformation("Match {MatchId} created for {A} and {B}, new series {SeriesId}",
                match.Id, first.Email, second.Email, series.Id);
        }

        return match;
    }

    public bool Leave(Guid userId)
    {
        lock (gate)
        {
            int index = queue.FindIndex(w => w.Player.UserId == userId);
            if (index < 0) return false;

            queue.RemoveAt(index);
            logger.LogInformation("Queue: {UserId} left", userId);
            return true;
        }
    }

    public Match? HandleDisconnect(Guid userId, string connectionId)
    {
        lock (gate)
        {
            // Only the connection they queued on. A phone that lost its socket in the background
            // comes back on a new one and queues again on it, while the server may not notice the
            // old one is dead for another twenty seconds. Going by the user alone, that late
            // notice took them out of the queue they had just rejoined, and their screen went on
            // saying they were waiting for an opponent who could never be paired with them.
            int removed = queue.RemoveAll(w => w.Player.UserId == userId && w.Player.ConnectionId == connectionId);
            if (removed > 0) logger.LogInformation("Queue: {UserId} dropped with their connection", userId);

            // The match is left standing. It used to be torn down here and forfeited, which
            // made glancing at a message in another app a lost match: the phone freezes a game
            // in the background and the socket goes with it. The player is marked away instead
            // and the match carries on without them -- see Absence -- until they come back or
            // have been gone too long, and it is that sweep which ends it.
            return matchesByUser.TryGetValue(userId, out var match) ? match : null;
        }
    }

    public Match? FindMatchFor(Guid userId)
    {
        lock (gate)
        {
            return matchesByUser.TryGetValue(userId, out var match) ? match : null;
        }
    }

    public IReadOnlyList<Match> ActiveMatches()
    {
        lock (gate)
        {
            // Distinct because both players map to the same match instance.
            return matchesByUser.Values.Distinct().ToList();
        }
    }

    public void EndMatch(Match match)
    {
        lock (gate)
        {
            matchesByUser.Remove(match.PlayerA.UserId);
            matchesByUser.Remove(match.PlayerB.UserId);
        }
    }
}
