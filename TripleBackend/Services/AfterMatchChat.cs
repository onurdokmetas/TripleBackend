namespace TripleBackend.Services;

public enum AfterMatchChatState
{
    /// <summary>No pair to talk in: the match was not played to the end, someone left, or chat is off.</summary>
    Unavailable,

    /// <summary>Recorded; the other one has not asked yet.</summary>
    Waiting,

    /// <summary>Both asked. The two can go on talking on the end screen.</summary>
    Started
}

/// <summary>
/// Chat that carries on after a match, on the end screen, when both players ask for it.
///
/// The user's feature: a match can end in the middle of a conversation, and the two may want to
/// finish it. Chat otherwise only exists inside a match -- SendChat looks the opponent up in the
/// live match table, and a match leaves that table the moment it ends -- so something has to
/// hold the pair afterwards. Not the rematch pair: that one is only opened while the series
/// still has hands to play, and the end of a series is exactly when two players are most
/// likely to want a last word.
///
/// Opened when a match is played to the end (a forfeit leaves nobody to talk to). Closed when
/// either leaves the end screen or drops, and forgotten silently when either starts a new
/// match -- a rematch has chat of its own. Chat switched off in the series stays off here:
/// the pair reads the series' switch rather than keeping one of its own.
///
/// Holds no messages. What is said goes to ChatMemory like any other line, for reports.
/// </summary>
public interface IAfterMatchChat
{
    void Open(Match match);

    /// <summary>
    /// This player asks to keep talking. Returns what that makes the pair, and the other player,
    /// who has to be told either way: that they are being asked, or that it has started.
    /// </summary>
    (AfterMatchChatState State, Guid OpponentId) Want(Guid userId);

    /// <summary>
    /// Who a message from this player goes to, if they are in a started pair with chat on and
    /// have not spoken within <paramref name="interval"/>. Null means drop it, for the reasons
    /// SendChat drops a message in a match.
    /// </summary>
    Guid? Recipient(Guid userId, TimeSpan interval);

    /// <summary>
    /// Switches chat off for the pair and the series -- a report or a block made on the end
    /// screen. Returns the other player when this is the moment it went off and they were
    /// talking, so they can be told the same thing a match tells them.
    /// </summary>
    Guid? Silence(Guid userId);

    /// <summary>This player left the end screen or dropped. Returns the other one, to be told.</summary>
    Guid? Close(Guid userId);

    /// <summary>A new match is starting for this player. Nobody is told: the match says enough.</summary>
    void Forget(Guid userId);
}

public sealed class AfterMatchChat(TimeProvider? time = null) : IAfterMatchChat
{
    private sealed class Pair
    {
        public required Guid A { get; init; }
        public required Guid B { get; init; }
        public required Series Series { get; init; }
        public bool WantA;
        public bool WantB;
        public DateTimeOffset LastA = DateTimeOffset.MinValue;
        public DateTimeOffset LastB = DateTimeOffset.MinValue;

        public bool Started => WantA && WantB;
        public Guid Other(Guid userId) => userId == A ? B : A;
    }

    private readonly Dictionary<Guid, Pair> byUser = [];
    private readonly Lock gate = new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private static bool ChatOff(Pair pair) => Volatile.Read(ref pair.Series.ChatOff) != 0;

    public void Open(Match match)
    {
        lock (gate)
        {
            var pair = new Pair { A = match.PlayerA.UserId, B = match.PlayerB.UserId, Series = match.Series };
            byUser[pair.A] = pair;
            byUser[pair.B] = pair;
        }
    }

    public (AfterMatchChatState State, Guid OpponentId) Want(Guid userId)
    {
        lock (gate)
        {
            if (!byUser.TryGetValue(userId, out var pair) || ChatOff(pair))
                return (AfterMatchChatState.Unavailable, Guid.Empty);

            if (userId == pair.A) pair.WantA = true;
            else pair.WantB = true;

            return (pair.Started ? AfterMatchChatState.Started : AfterMatchChatState.Waiting, pair.Other(userId));
        }
    }

    public Guid? Recipient(Guid userId, TimeSpan interval)
    {
        lock (gate)
        {
            if (!byUser.TryGetValue(userId, out var pair)) return null;
            if (!pair.Started || ChatOff(pair)) return null;

            var now = clock.GetUtcNow();
            bool isA = userId == pair.A;
            var last = isA ? pair.LastA : pair.LastB;

            if (now - last < interval) return null;

            if (isA) pair.LastA = now;
            else pair.LastB = now;

            return pair.Other(userId);
        }
    }

    public Guid? Silence(Guid userId)
    {
        lock (gate)
        {
            if (!byUser.TryGetValue(userId, out var pair)) return null;

            bool wasTalking = pair.Started;
            bool newlyOff = Interlocked.Exchange(ref pair.Series.ChatOff, 1) == 0;

            return wasTalking && newlyOff ? pair.Other(userId) : null;
        }
    }

    public Guid? Close(Guid userId)
    {
        lock (gate)
        {
            if (!byUser.TryGetValue(userId, out var pair)) return null;

            byUser.Remove(pair.A);
            byUser.Remove(pair.B);

            return pair.Other(userId);
        }
    }

    public void Forget(Guid userId)
    {
        lock (gate)
        {
            if (!byUser.TryGetValue(userId, out var pair)) return;

            byUser.Remove(pair.A);
            byUser.Remove(pair.B);
        }
    }
}
