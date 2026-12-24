using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TripleBackend.Authorization;
using TripleBackend.Data;
using TripleBackend.Options;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

public sealed record OnlineResponse(int Count, int QueueLength);

/// <summary>One player with the game open. Username is null for an account that has not chosen one.</summary>
public sealed record OnlinePlayer(string? Username);

/// <summary>
/// Everyone online, by name in alphabetical order, with the accounts that have no name yet at
/// the end.
/// </summary>
public sealed record OnlinePlayersResponse(List<OnlinePlayer> Players);

/// <summary>
/// The count is anonymous on purpose: the main menu shows the player count before anyone has
/// signed in, and the number reveals nothing sensitive. The names are another matter -- see
/// <see cref="Players"/>.
/// </summary>
[ApiController]
[Route("api/online")]
public sealed class OnlineController(
    IOnlineTracker onlineTracker,
    IMatchmakingService matchmaking,
    AppDbContext db,
    IOptions<AdminOptions> admin) : ControllerBase
{
    [HttpGet]
    public OnlineResponse Get() => new(onlineTracker.Count, matchmaking.QueueLength);

    /// <summary>
    /// Who is online, for the accounts in <see cref="AdminOptions.Emails"/> only (the user's
    /// request, 10 October: pressing "online: X" lists them, and a name opens the profile).
    /// Anyone else gets 404, as though there were nothing here: the list says who is playing
    /// right now, which no other player should be able to ask.
    /// </summary>
    [HttpGet("players")]
    [Authorize]
    [ProducesResponseType<OnlinePlayersResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Players(CancellationToken ct)
    {
        var callerId = User.GetUserId();
        if (callerId is null) return NotFound();

        // The normalized address, not the plain one: it is set only from an address the
        // provider verified. The dev sign-in on the test server writes whatever address it is
        // given into Email, and matching on that would let anyone with its secret type the
        // admin's address and read this list.
        string? email = await db.Users.Where(u => u.Id == callerId).Select(u => u.EmailNormalized).SingleOrDefaultAsync(ct);

        bool allowed = email is not null && admin.Value.Emails.Any(e => Emails.Normalize(e) == email);

        if (!allowed) return NotFound();

        var ids = onlineTracker.UserIds.ToList();

        var names = await db.Users
            .Where(u => ids.Contains(u.Id))
            .Select(u => u.Username)
            .ToListAsync(ct);

        var players = names
            .OrderBy(n => n is null)
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => new OnlinePlayer(n))
            .ToList();

        return Ok(new OnlinePlayersResponse(players));
    }
}
