using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TripleBackend.Options;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>
/// Google Play's real-time developer notifications, pushed by a Pub/Sub subscription. A 2xx
/// answer tells Pub/Sub the message is done; anything else and it is sent again, with backoff,
/// for up to a week. So: 204 for everything handled or deliberately dropped, 500 only when
/// Google could not be asked and asking again later can help.
///
/// Test and live run off one topic (Play allows one per app), each with its own subscription.
/// Each server acts only on the tokens its own database has, and drops the rest.
/// </summary>
[ApiController]
[Route("api/google/rtdn")]
[AllowAnonymous]
public sealed class PlayNotificationsController(
    IPubSubPushVerifier verifier,
    IPurchaseService purchases,
    IOptions<GooglePlayOptions> options,
    ILogger<PlayNotificationsController> logger) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        if (!verifier.IsConfigured) return NotFound();

        if (!await verifier.VerifyAsync(Request.Headers.Authorization.ToString()))
            return Unauthorized();

        string body;
        using (var reader = new StreamReader(Request.Body))
            body = await reader.ReadToEndAsync(ct);

        var notification = PlayNotification.FromPushBody(body);

        if (notification is null)
        {
            logger.LogWarning("Play notification that could not be read");
            return NoContent();
        }

        if (notification.PackageName != options.Value.PackageName)
        {
            logger.LogWarning("Play notification for another package: {Package}", notification.PackageName);
            return NoContent();
        }

        switch (notification.Kind)
        {
            case PlayNotificationKind.Test:
                logger.LogInformation("Play test notification received");
                return NoContent();

            case PlayNotificationKind.Subscription:
            case PlayNotificationKind.Voided:
                break;

            default:
                return NoContent();
        }

        try
        {
            var outcome = await purchases.ApplyGoogleNotificationAsync(notification.PurchaseToken ?? "", ct);

            logger.LogInformation("Play notification {Kind} {Type}: {Outcome}",
                notification.Kind, notification.Type, outcome);

            return NoContent();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Play notification {Kind} {Type} could not be applied", notification.Kind, notification.Type);
            return StatusCode(StatusCodes.Status500InternalServerError);
        }
    }
}
