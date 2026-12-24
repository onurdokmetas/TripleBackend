using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripleBackend.Authorization;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>
/// The time the game counted in each of its parts, a day at a time (see UsageDay). Read by
/// hand from the table, to see where players spend their time.
///
/// Anonymous for the reason the error reports are: practice and single player are played
/// without an account, and they are half of what the question is about. A token is still read
/// when one comes.
/// </summary>
[ApiController]
[Route("api/usage")]
[AllowAnonymous]
public sealed class UsageController(IUsageService usage) : ControllerBase
{
    /// <summary>
    /// 204 when the game is done with these days, stored or dropped over a limit. 503 only when
    /// sending them again will help; 400 for a send with no install id.
    /// </summary>
    [HttpPost]
    [RequestSizeLimit(16 * 1024)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Submit([FromBody] UsageInput input, CancellationToken ct)
    {
        return await usage.SubmitAsync(User.GetUserId(), input, ct) switch
        {
            UsageOutcome.Invalid => BadRequest(new ProblemDetails { Title = "Install id is required" }),
            UsageOutcome.Retry => StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => NoContent()
        };
    }
}
