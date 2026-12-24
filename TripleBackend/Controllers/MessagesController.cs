using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using TripleBackend.Authorization;
using TripleBackend.Hubs;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

public sealed record SendMessageRequest(string? Text);

/// <summary>What became of a message: "sent" with the line, or why not.</summary>
public sealed record SendMessageResponse(string Result, ConversationLineDto? Message);

/// <summary>
/// Pushed to the recipient the moment a message is stored: who it is from, so an open
/// conversation with them can read itself again and anything else can count it. The words are
/// not in it -- the conversation is read from the server, which also marks it read.
/// </summary>
public sealed record DirectMessageNotice(string FromUserId, string? FromUsername);

/// <summary>
/// Messages between friends, outside a match: the conversation, and writing to it.
///
/// Addressed by the friend's account id. A friend's profile carries it -- the server withholds
/// it only where there is no friendship -- and there is no conversation without one.
/// </summary>
[ApiController]
[Route("api/messages")]
[Authorize]
public sealed class MessagesController(
    IDirectMessageService messages,
    IUserService users,
    IHubContext<GameHub> hub) : ControllerBase
{
    /// <summary>Who has written that this player has not read, one entry per friend.</summary>
    [HttpGet("unread")]
    [ProducesResponseType<UnreadDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Unread(CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me is null) return Unauthorized();

        return Ok(await messages.UnreadAsync(me.Value, ct));
    }

    /// <summary>The conversation, oldest first, and what was waiting in it marked read.</summary>
    [HttpGet("{friendId:guid}")]
    [ProducesResponseType<ConversationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid friendId, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me is null) return Unauthorized();

        var conversation = await messages.ConversationAsync(me.Value, friendId, ct);
        if (conversation is null) return NotFound(new ProblemDetails { Title = "Not friends" });

        return Ok(conversation);
    }

    /// <summary>
    /// Writes to a friend. Always 200 with a word, like the hub's endpoints, so the client reads
    /// one shape: "sent", "empty", "not_friends", "chat_off", "too_fast".
    /// </summary>
    [HttpPost("{friendId:guid}")]
    [ProducesResponseType<SendMessageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Send(Guid friendId, [FromBody] SendMessageRequest request, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me is null) return Unauthorized();

        var result = await messages.SendAsync(me.Value, friendId, request.Text, ct);

        // Live, the user's request: the other side sees it the moment it is stored. To the
        // account rather than a socket, so every device they are signed in on hears it; nobody
        // connected, nothing happens, and it waits for them to open the game.
        if (result.Outcome == MessageSendOutcome.Sent)
        {
            var name = await users.GetUsernameAsync(me.Value, ct);
            await hub.Clients.User(friendId.ToString())
                     .SendAsync("DirectMessage", new DirectMessageNotice(me.Value.ToString(), name), ct);
        }

        string word = result.Outcome switch
        {
            MessageSendOutcome.Sent => "sent",
            MessageSendOutcome.Empty => "empty",
            MessageSendOutcome.NotFriends => "not_friends",
            MessageSendOutcome.ChatOff => "chat_off",
            _ => "too_fast"
        };

        return Ok(new SendMessageResponse(word, result.Message));
    }
}
