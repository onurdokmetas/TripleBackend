using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using TripleBackend.Authorization;
using TripleBackend.Hubs;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

public sealed record AddFriendRequest(string? Username);

public sealed record FriendActionResponse(bool Ok, string Result);

[ApiController]
[Route("api/friends")]
[Authorize]
public sealed class FriendsController(
    IFriendshipService friends,
    IHubContext<GameHub> hub) : ControllerBase
{
    /// <summary>
    /// Tells the other side that the friendship moved, so their menu can say so without them
    /// having to open a screen and come back.
    ///
    /// Every route here does this. The hub already sent it from the in-match "add friend",
    /// which is why the event existed and why nothing else appeared to need it -- but that is
    /// one of four ways a friendship changes, and the other three go through this controller.
    /// The message carries nothing: it says something changed, and the client re-counts.
    /// </summary>
    private Task NotifyAsync(Guid? otherUserId)
    {
        if (otherUserId is null) return Task.CompletedTask;

        return hub.Clients.User(otherUserId.Value.ToString()).SendAsync("FriendsChanged");
    }

    /// <summary>
    /// Friends, requests waiting on this player, and requests they are waiting on. One call
    /// rather than three: the friend screen shows all of it at once.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        return Ok(await friends.ListAsync(userId.Value, ct));
    }

    /// <summary>
    /// Asks by name, which is the only handle a player has on someone they are not already
    /// connected to. Answering "not found" for a name that does not exist is unavoidable —
    /// it is what the player needs to know — but nothing else about the account is revealed.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] AddFriendRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        var (outcome, addresseeId) = await friends.RequestByUsernameAsync(
            userId.Value, request.Username, ct);

        //Answered as sent to someone the other side has blocked: being blocked is never told.
        //Nothing reaches the blocker, which is the part that matters.
        if (outcome == FriendRequestOutcome.BlockedByThem)
            return Ok(new FriendActionResponse(true, "sent"));

        bool ok = outcome is FriendRequestOutcome.Sent or FriendRequestOutcome.Accepted;

        //Only when something actually moved. "Already pending" changes nothing on their side,
        //and telling them anyway would make the count flicker for no reason.
        if (ok) await NotifyAsync(addresseeId);

        return Ok(new FriendActionResponse(ok, Wire(outcome)));
    }

    [HttpPost("{friendshipId:guid}/accept")]
    public async Task<IActionResult> Accept(Guid friendshipId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        var requesterId = await friends.AcceptAsync(userId.Value, friendshipId, ct);

        if (requesterId is null) return NotFound();

        //The one who asked is the one waiting to hear.
        await NotifyAsync(requesterId);

        return Ok(new FriendActionResponse(true, "accepted"));
    }

    /// <summary>
    /// Removes a friend, declines a request, or withdraws one. All the same row, and either
    /// side may do it — which is why there is no separate "decline".
    /// </summary>
    [HttpDelete("{friendshipId:guid}")]
    public async Task<IActionResult> Remove(Guid friendshipId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        var otherId = await friends.RemoveAsync(userId.Value, friendshipId, ct);

        if (otherId is null) return NotFound();

        //Covers all three of declining, withdrawing and unfriending: whoever is left has a
        //list that is now wrong.
        await NotifyAsync(otherId);

        return Ok(new FriendActionResponse(true, "removed"));
    }

    private static string Wire(FriendRequestOutcome outcome) => outcome switch
    {
        FriendRequestOutcome.Sent => "sent",
        FriendRequestOutcome.Accepted => "accepted",
        FriendRequestOutcome.AlreadyFriends => "already_friends",
        FriendRequestOutcome.AlreadyPending => "already_pending",
        FriendRequestOutcome.Blocked => "blocked",
        FriendRequestOutcome.BlockedByThem => "sent",
        FriendRequestOutcome.NoSuchPlayer => "not_found",
        _ => "self"
    };
}
