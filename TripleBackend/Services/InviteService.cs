namespace TripleBackend.Services;

/// <summary>
/// One player asking a friend to play. The asker's <see cref="MatchPlayer"/> is kept whole
/// because accepting builds a match out of it, and by then the asker may not be reachable to
/// rebuild it from.
/// </summary>
public sealed record Invite(Guid Id, MatchPlayer From, Guid ToUserId, DateTimeOffset CreatedAt);

public interface IInviteService
{
    /// <summary>Records an invitation and returns it. One at a time per pair.</summary>
    Invite Create(MatchPlayer from, Guid toUserId);

    /// <summary>
    /// Consumes an invitation, if it exists and belongs to this player. Single use: accepting
    /// and declining both take it, so a double tap cannot start two matches.
    /// </summary>
    Invite? Take(Guid inviteId, Guid byUserId);

    /// <summary>
    /// Drops everything this player sent or was sent — they dropped the connection or went
    /// into a match. Returns the invitations so the other side can be told they are dead.
    /// </summary>
    IReadOnlyList<Invite> Clear(Guid userId);
}

/// <summary>
/// Invitations live in memory for the same reason matches do, and disappear on restart.
///
/// They also expire. There used to be no expiry, on the grounds that an unanswered invitation
/// costs nothing — but it does cost something to the sender, whose own screen says "invited"
/// for as long as the invitation is alive, and who has no way to tell a friend who stepped away
/// from one who is about to answer. Ten minutes is long enough to answer and short enough that
/// the sender is not left waiting on someone who has gone.
///
/// Expiry is checked when the table is touched rather than swept on a timer: nothing observes
/// an invitation except through these three methods, so an expired row that no one has asked
/// about yet is a row that has harmed nobody. The client counts the same ten minutes down on
/// its own, so both ends stop offering it at the same moment without a message passing.
/// </summary>
public sealed class InviteService : IInviteService
{
    /// <summary>Kept in step with the client's own countdown. Changing one means changing both.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly Dictionary<Guid, Invite> byId = [];
    private readonly Lock gate = new();

    /// <summary>Caller must hold <see cref="gate"/>.</summary>
    private void DropExpired(DateTimeOffset now)
    {
        var dead = byId.Values.Where(i => now - i.CreatedAt >= Lifetime).ToList();

        foreach (var invite in dead) byId.Remove(invite.Id);
    }

    public Invite Create(MatchPlayer from, Guid toUserId)
    {
        var now = DateTimeOffset.UtcNow;
        var invite = new Invite(Guid.CreateVersion7(), from, toUserId, now);

        lock (gate)
        {
            DropExpired(now);

            // A second invitation to the same person replaces the first: the friend list shows
            // one button, and two live invitations from one player would be two ways into the
            // same match.
            var stale = byId.Values
                .Where(i => i.From.UserId == from.UserId && i.ToUserId == toUserId)
                .ToList();

            foreach (var old in stale) byId.Remove(old.Id);

            byId[invite.Id] = invite;
        }

        return invite;
    }

    public Invite? Take(Guid inviteId, Guid byUserId)
    {
        lock (gate)
        {
            DropExpired(DateTimeOffset.UtcNow);

            //An expired invitation is gone by the line above, so this reads "no such invitation"
            //-- which is what the caller already does the right thing with.
            if (!byId.TryGetValue(inviteId, out var invite)) return null;

            // Either end may take it: the addressee by answering, the sender by cancelling.
            if (invite.ToUserId != byUserId && invite.From.UserId != byUserId) return null;

            byId.Remove(inviteId);
            return invite;
        }
    }

    public IReadOnlyList<Invite> Clear(Guid userId)
    {
        lock (gate)
        {
            //Expired ones are dropped rather than returned: the other side has already stopped
            //showing them, so telling it to cancel one would be a message about nothing.
            DropExpired(DateTimeOffset.UtcNow);

            var affected = byId.Values
                .Where(i => i.From.UserId == userId || i.ToUserId == userId)
                .ToList();

            foreach (var invite in affected) byId.Remove(invite.Id);

            return affected;
        }
    }
}
