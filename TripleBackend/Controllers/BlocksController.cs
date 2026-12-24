using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using TripleBackend.Authorization;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>The blocked list, as the screen that lets a player undo one needs it.</summary>
public sealed record BlockListResponse(BlockedPlayerDto[] Blocked);

/// <summary>Who to block, by the only handle the profile of a non-friend carries.</summary>
public sealed record BlockRequest([Required] string Username);

/// <summary>
/// Who a player refuses to be put in front of.
///
/// Everything here goes by username, and that is not a shortcut. A profile carries an account
/// id only when there is a friendship -- the server withholds it otherwise -- and blocking is
/// offered exactly where there is no friendship, so the name is the only handle the screen has.
/// It is also the handle a friend request already uses, so the two read alike.
///
/// The block in a match does not come through here at all: GameHub.BlockOpponent reads the
/// opponent off the board, because in a match the client is never told who it is playing and an
/// endpoint taking a name there would become the way to find out.
/// </summary>
[ApiController]
[Route("api/blocks")]
[Authorize]
public sealed class BlocksController(IBlockService blocks) : ControllerBase
{
    /// <summary>Everyone this player has blocked, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<BlockListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        return Ok(new BlockListResponse(await blocks.ListAsync(userId.Value, ct)));
    }

    /// <summary>
    /// Blocks someone by name.
    ///
    /// By name and not by id, because a profile only carries an id when there is a friendship
    /// -- and blocking is offered exactly where there is not one. That is the same reason a
    /// friend request goes by name. The block itself is stored against the account, so it
    /// survives them renaming themselves.
    ///
    /// Refused for a friend: the player's own rule, and it keeps the two facts from ever having
    /// to be true at once. The client hides the row for a friend; this is the same rule where
    /// it cannot be bypassed.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Block([FromBody] BlockRequest request, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me is null) return Unauthorized();

        var outcome = await blocks.BlockByUsernameAsync(me.Value, request.Username, ct);

        return outcome switch
        {
            BlockOutcome.Blocked => NoContent(),
            BlockOutcome.NotFound => NotFound(new ProblemDetails { Title = "No such player" }),
            BlockOutcome.Self => BadRequest(new ProblemDetails { Title = "Cannot block yourself" }),
            _ => Conflict(new ProblemDetails { Title = "Remove the friendship first" })
        };
    }

    /// <summary>
    /// Lifts a block. Only the person who made it can lift it, which is what makes a separate
    /// row per direction worth having.
    ///
    /// Answers the same whether or not there was anything to lift: the player wanted this
    /// person off their list and they are off it.
    /// </summary>
    [HttpDelete("{username}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unblock(string username, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me is null) return Unauthorized();

        await blocks.UnblockByUsernameAsync(me.Value, username, ct);

        return NoContent();
    }
}
