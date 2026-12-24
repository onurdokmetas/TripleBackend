using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using TripleBackend.Authorization;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>Who to report, by the only handle the profile of a non-friend carries.</summary>
public sealed record ReportRequest([Required] string Username);

/// <summary>
/// Reports made from a profile.
///
/// By name, for the reason BlocksController gives: a profile carries an account id only when
/// there is a friendship, and a report -- which blocks -- is offered exactly where there is not
/// one. The reports made in a match and on its end screen do not come through here:
/// GameHub.ReportOpponent reads the opponent on the server, so no client has to name them.
/// </summary>
[ApiController]
[Route("api/reports")]
[Authorize]
public sealed class ReportsController(IReportService reports) : ControllerBase
{
    /// <summary>
    /// Reports someone and blocks them. Refused for a friend, like a block: the friendship
    /// comes off first. The recent messages between the two go with it if the match was
    /// recent enough for them still to be in memory.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Report([FromBody] ReportRequest request, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me is null) return Unauthorized();

        var outcome = await reports.ReportByUsernameAsync(me.Value, request.Username, ct);

        return outcome switch
        {
            ReportOutcome.Reported => NoContent(),
            ReportOutcome.NotFound => NotFound(new ProblemDetails { Title = "No such player" }),
            ReportOutcome.Self => BadRequest(new ProblemDetails { Title = "Cannot report yourself" }),
            _ => Conflict(new ProblemDetails { Title = "Remove the friendship first" })
        };
    }
}
