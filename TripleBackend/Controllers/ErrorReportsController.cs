using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripleBackend.Authorization;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>
/// Reports the game sends about itself: the computer finding no card to play, a board that
/// stopped moving, an error nothing caught. Read by hand from the table (see ErrorReport).
///
/// Anonymous on purpose. Most of what can go wrong happens in a game against the computer,
/// which is played without an account -- and a report that needs a working sign-in would miss
/// exactly the phones in the worst state. A token is still read when one comes, so a signed-in
/// player's reports carry their account.
/// </summary>
[ApiController]
[Route("api/error-reports")]
[AllowAnonymous]
public sealed class ErrorReportsController(IErrorReportService reports) : ControllerBase
{
    /// <summary>
    /// 204 whether it was stored or dropped over a limit: either way the game is done with it
    /// and should not send it again. 400 only for a report with nothing to place it by.
    /// </summary>
    [HttpPost]
    [RequestSizeLimit(128 * 1024)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Submit([FromBody] ErrorReportInput input, CancellationToken ct)
    {
        var outcome = await reports.SubmitAsync(User.GetUserId(), input, ct);

        return outcome == ErrorReportOutcome.Invalid
            ? BadRequest(new ProblemDetails { Title = "Install id and kind are required" })
            : NoContent();
    }
}
