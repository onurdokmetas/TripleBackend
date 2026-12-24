namespace TripleBackend.Services;

public enum RematchState
{
    /// <summary>Nobody left to play again with: the pair was cancelled, or there never was one.</summary>
    Unavailable,

    /// <summary>Recorded, but the opponent has not asked yet.</summary>
    Waiting,

    /// <summary>Both sides asked. The caller starts the match.</summary>
    Ready
}

public sealed record RematchRequest(RematchState State, MatchPlayer? PlayerA, MatchPlayer? PlayerB, Series? Series);

/// <summary>
/// What cancelling left behind: the opponent to tell, and the series that has just stopped.
/// Both or neither — there is no cancellation without a pair.
/// </summary>
public sealed record RematchCancellation(MatchPlayer Opponent, Series Series);

/// <summary>
/// Remembers the two players sitting on an end-of-match screen and which of them has asked
/// for another game. A rematch takes both sides, so something has to hold the pair after the
/// match itself is gone from the matchmaking table — that table only knows live games.
///
/// There is deliberately no expiry. A player who asks and then walks away from the phone is
/// the same problem as a player who goes quiet mid-match, and the move clock already handles
/// that; meanwhile the one still waiting is never stuck, because leaving for the main menu
/// cancels the pair.
/// </summary>
public interface IRematchService
{
    /// <summary>Opens the window after a match is played to the end.</summary>
    void Open(Match match);

    /// <summary>
    /// Records that this player wants another game. The connection id travels with the
    /// request rather than being taken from the finished match: the client may have
    /// reconnected while the end screen was up.
    /// </summary>
    RematchRequest Request(Guid userId, string connectionId);

    /// <summary>
    /// Cancels the pair — the player went back to the menu or dropped. Returns the opponent
    /// so they can be told the offer is dead, whether or not they had asked: their rematch
    /// button is live and pressing it would now go nowhere.
    ///
    /// The series comes back with it, because nobody asking for another hand is one of the
    /// ways a series ends, and whoever is ahead at that point has won it.
    /// </summary>
    RematchCancellation? Cancel(Guid userId);
}

public sealed class RematchService(ILogger<RematchService> logger) : IRematchService
{
    private sealed class Pending
    {
        public required MatchPlayer A { get; set; }
        public required MatchPlayer B { get; set; }
        public required Series Series { get; init; }
        public bool AskedA { get; set; }
        public bool AskedB { get; set; }
    }

    //Both players map to the same instance, so either side's request is seen by the other.
    private readonly Dictionary<Guid, Pending> byUser = [];
    private readonly Lock gate = new();

    public void Open(Match match)
    {
        var pending = new Pending { A = match.PlayerA, B = match.PlayerB, Series = match.Series };

        lock (gate)
        {
            byUser[match.PlayerA.UserId] = pending;
            byUser[match.PlayerB.UserId] = pending;
        }
    }

    public RematchRequest Request(Guid userId, string connectionId)
    {
        lock (gate)
        {
            if (!byUser.TryGetValue(userId, out var pending))
            {
                // Ordinary once the opponent has walked off the end screen, but it is the
                // only trace of a rematch button that answered "unavailable", so it is worth
                // a line when reading a session back.
                logger.LogInformation("Rematch unavailable for user {UserId}: no pending pair", userId);

                return new RematchRequest(RematchState.Unavailable, null, null, null);
            }

            if (pending.A.UserId == userId)
            {
                pending.A = pending.A with { ConnectionId = connectionId };
                pending.AskedA = true;
            }
            else
            {
                pending.B = pending.B with { ConnectionId = connectionId };
                pending.AskedB = true;
            }

            if (!pending.AskedA || !pending.AskedB)
            {
                logger.LogInformation("Rematch requested by {Player}, waiting for opponent",
                    pending.A.UserId == userId ? pending.A.Email : pending.B.Email);

                // The pair comes back with it, so the caller can tell the other player they are
                // being asked -- the user wanted that said on their end screen.
                return new RematchRequest(RematchState.Waiting, pending.A, pending.B, null);
            }

            // Consumed: the pair must not be able to start a second match.
            byUser.Remove(pending.A.UserId);
            byUser.Remove(pending.B.UserId);

            logger.LogInformation("Rematch agreed between {A} and {B}", pending.A.Email, pending.B.Email);

            // The series travels with it: the next hand is the same match carrying on, and
            // the game score has to keep adding up across it.
            return new RematchRequest(RematchState.Ready, pending.A, pending.B, pending.Series);
        }
    }

    public RematchCancellation? Cancel(Guid userId)
    {
        lock (gate)
        {
            if (!byUser.TryGetValue(userId, out var pending)) return null;

            byUser.Remove(pending.A.UserId);
            byUser.Remove(pending.B.UserId);

            var leaver = pending.A.UserId == userId ? pending.A : pending.B;
            var opponent = pending.A.UserId == userId ? pending.B : pending.A;

            // The counterpart to "Rematch agreed". Without it the whole decline path — the
            // one branch two-device testing kept failing to confirm — left no trace in the
            // log at all, so a working run and a broken one read identically.
            logger.LogInformation("Rematch cancelled by {Leaver}, telling {Opponent}",
                leaver.Email, opponent.Email);

            return new RematchCancellation(opponent, pending.Series);
        }
    }
}
