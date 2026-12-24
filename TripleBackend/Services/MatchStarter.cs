using Microsoft.AspNetCore.SignalR;
using TripleBackend.Hubs;

namespace TripleBackend.Services;

/// <summary>
/// Starts a match that has been built: tells both players, deals, and starts the clock.
///
/// Out of the hub because the hub is no longer the only thing that makes matches. The queue
/// sweep pairs two players who were kept apart by a block once the grace period is up, and
/// it runs with no hub call behind it -- no Context, no caller's Clients, no Groups. So the
/// start goes through IHubContext, which reaches every connection from anywhere, the way
/// MatchFlowService already writes to clients.
///
/// One place for all four ways into a match -- the queue, the sweep, an accepted invitation
/// and a rematch -- so what a match begins with cannot drift between them.
/// </summary>
public interface IMatchStarter
{
    Task StartAsync(Match match, CancellationToken cancellationToken);

    /// <summary>
    /// Drops every invitation this player sent or was sent, and tells the other end of each so
    /// its screen stops offering a game that can no longer happen. Both reasons for calling it
    /// -- going into a match, and dropping the connection -- leave the invitations equally
    /// dead, which is why they share this.
    /// </summary>
    Task CancelInvitesForAsync(Guid userId);

    /// <summary>
    /// The MatchFound this player was sent for a match already under way, worked out again. For
    /// a client that was closed and opened again inside the time an absence is allowed: it has
    /// forgotten the match, and this is everything it needs to build the board again.
    /// </summary>
    Task<MatchFound> DescribeForAsync(Match match, Guid userId, CancellationToken cancellationToken);
}

public sealed class MatchStarter(
    IHubContext<GameHub> hub,
    IFriendshipService friends,
    IBlockService blocks,
    IReportService reports,
    IInviteService invites,
    IMatchFlowService flow,
    IChatMemory chat,
    IAfterMatchChat afterChat,
    IUserService users,
    ILogger<MatchStarter> logger) : IMatchStarter
{
    public async Task StartAsync(Match match, CancellationToken cancellationToken)
    {
        // Whatever end-screen conversation either of them was in is over: this match has chat
        // of its own, and a rematch is the same two people carrying on in it.
        afterChat.Forget(match.PlayerA.UserId);
        afterChat.Forget(match.PlayerB.UserId);

        // Each one's last opponent, so a report from the end screen still knows who it is about
        // once the match has left the table. Every hand, which keeps it fresh across a series.
        chat.Paired(match.PlayerA.UserId, match.PlayerB.UserId, match.Series.Id);

        await hub.Groups.AddToGroupAsync(match.PlayerA.ConnectionId, match.GroupName);
        await hub.Groups.AddToGroupAsync(match.PlayerB.ConnectionId, match.GroupName);

        // Both players are busy from here, so every invitation either of them was part of is
        // dead. Only a dropped connection used to say so, which left a player who had asked
        // three friends and then queued with three friends still looking at an offer -- and
        // pressing it got "busy", a dead end with no way to clear it but waiting ten minutes.
        //
        // Here rather than in the callers: this is where the queue, an accepted invitation and
        // a rematch meet, and the rule is about being in a match, not about which door was
        // used. The invitation that built this match is already gone -- Take consumed it before
        // we got here -- so nobody is told their own accepted invitation was cancelled.
        await CancelInvitesForAsync(match.PlayerA.UserId);
        await CancelInvitesForAsync(match.PlayerB.UserId);

        // Asked once here rather than every time the menu opens: it cannot change during a
        // match except by one of them adding the other, and that path tells both clients itself.
        // Per side, because a request has a direction: one of them asked and the other was asked.
        var relationA = await friends.RelationAsync(
            match.PlayerA.UserId, match.PlayerB.UserId, cancellationToken);
        var relationB = await friends.RelationAsync(
            match.PlayerB.UserId, match.PlayerA.UserId, cancellationToken);

        bool areFriends = relationA.State == "friends";

        // A blocked pair that got matched anyway -- the queue's rule is soft, so this happens
        // when nobody else came within the grace period -- starts with chat already closed.
        // That is the whole of what a block does to a match: it costs neither player the game,
        // it just means the two of them are not going to talk.
        if (await blocks.EitherBlockedAsync(match.PlayerA.UserId, match.PlayerB.UserId,
                                            cancellationToken))
            Interlocked.Exchange(ref match.Series.ChatOff, 1);

        // Carried on every hand, not just the first. The switch lives on the series, so the
        // second game of a series has to be told chat is already closed -- otherwise the client
        // starts the hand with its own idea of the state and the button comes back. The server
        // is the one that knows, so it says.
        bool chatOff = Volatile.Read(ref match.Series.ChatOff) != 0;

        // Asked per side, not once: this says whether THIS player has blocked the other, and
        // the menu uses it to stop offering something already done. Blocking is one person's
        // decision, so the answer differs by who is asking.
        bool aBlocked = await blocks.HasBlockedAsync(match.PlayerA.UserId, match.PlayerB.UserId,
                                                     cancellationToken);
        bool bBlocked = await blocks.HasBlockedAsync(match.PlayerB.UserId, match.PlayerA.UserId,
                                                     cancellationToken);

        // Same shape: whether this side has already reported the other this week.
        bool aReported = await reports.HasReportedRecentlyAsync(match.PlayerA.UserId, match.PlayerB.UserId,
                                                                cancellationToken);
        bool bReported = await reports.HasReportedRecentlyAsync(match.PlayerB.UserId, match.PlayerA.UserId,
                                                                cancellationToken);

        // Read every hand like the rest, so a picture changed between hands of a series shows.
        var lookA = await users.GetLookAsync(match.PlayerA.UserId, cancellationToken);
        var lookB = await users.GetLookAsync(match.PlayerB.UserId, cancellationToken);

        await hub.Clients.Client(match.PlayerA.ConnectionId).SendAsync("MatchFound",
            new MatchFound(match.Id.ToString(), match.PlayerB.DisplayName, match.PlayerAStarts, areFriends,
                           chatOff, aBlocked, relationA.State, aReported, lookB.Picture, lookB.Country));

        await hub.Clients.Client(match.PlayerB.ConnectionId).SendAsync("MatchFound",
            new MatchFound(match.Id.ToString(), match.PlayerA.DisplayName, !match.PlayerAStarts, areFriends,
                           chatOff, bBlocked, relationB.State, bReported, lookA.Picture, lookA.Country));

        logger.LogInformation("Match {MatchId} started, first move: {Starter}",
            match.Id, match.PlayerAStarts ? match.PlayerA.Email : match.PlayerB.Email);

        // Deals the opening state and starts the move clock.
        await flow.StartAsync(match);
    }

    public async Task<MatchFound> DescribeForAsync(Match match, Guid userId, CancellationToken cancellationToken)
    {
        // The same questions StartAsync asks, for one side. Asked again rather than remembered:
        // any of them can have changed since the match began -- a friend request answered, a
        // report made from the in-match menu.
        bool isA = match.IsPlayerA(userId);
        var me = match.PlayerFor(isA);
        var other = match.PlayerFor(!isA);

        var relation = await friends.RelationAsync(me.UserId, other.UserId, cancellationToken);
        bool chatOff = Volatile.Read(ref match.Series.ChatOff) != 0;
        bool blocked = await blocks.HasBlockedAsync(me.UserId, other.UserId, cancellationToken);
        bool reported = await reports.HasReportedRecentlyAsync(me.UserId, other.UserId, cancellationToken);
        var look = await users.GetLookAsync(other.UserId, cancellationToken);

        return new MatchFound(match.Id.ToString(), other.DisplayName, isA == match.PlayerAStarts,
            relation.State == "friends", chatOff, blocked, relation.State, reported, look.Picture, look.Country);
    }

    public async Task CancelInvitesForAsync(Guid userId)
    {
        foreach (var invite in invites.Clear(userId))
        {
            var other = invite.From.UserId == userId ? invite.ToUserId : invite.From.UserId;

            await hub.Clients.User(other.ToString()).SendAsync("InviteCancelled", invite.Id.ToString());
        }
    }
}
