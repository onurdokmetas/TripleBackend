using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;

namespace TripleBackend.Controllers;

/// <summary>
/// Pictures the server keeps itself (see UserPicture): today, the ones copied from Facebook.
///
/// Anonymous because the client downloads them the way it downloads Google's, with a plain
/// texture request and no header. Nothing is given away by that: the address is a random token
/// that only reaches players who could already see the picture -- the opponent, and whoever
/// opens the profile -- and it names no account.
/// </summary>
[ApiController]
[Route("api/pictures")]
[AllowAnonymous]
public sealed class PicturesController(AppDbContext db) : ControllerBase
{
    [HttpGet("{token}")]
    public async Task<IActionResult> Get(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 32) return NotFound();

        var picture = await db.UserPictures
            .Where(p => p.Token == token)
            .Select(p => new { p.ContentType, p.Data })
            .FirstOrDefaultAsync(ct);

        if (picture is null) return NotFound();

        // The address carries a version (?v=) that changes with the picture, so a copy can be
        // kept for as long as a client likes.
        Response.Headers.CacheControl = "public, max-age=604800";
        return File(picture.Data, picture.ContentType);
    }
}
