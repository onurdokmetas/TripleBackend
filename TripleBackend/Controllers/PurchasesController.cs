using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripleBackend.Authorization;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

public sealed record GooglePurchaseRequest(string? PurchaseToken);

/// <summary>
/// <paramref name="Error"/> is null when the purchase was accepted, otherwise "not_configured",
/// "invalid" or "other_account"; the game turns it into its own words. The entitlement is the
/// account's as it now stands, so the phone can drop the ads without a second call.
/// </summary>
public sealed record PurchaseResponse(string? Error, EntitlementDto Entitlement);

[ApiController]
[Route("api/purchases")]
[Authorize]
public sealed class PurchasesController(IPurchaseService purchases) : ControllerBase
{
    [HttpPost("google")]
    public async Task<IActionResult> Google([FromBody] GooglePurchaseRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        var result = await purchases.VerifyGoogleAsync(userId.Value, request.PurchaseToken ?? "", ct);

        string? error = result.Error switch
        {
            PurchaseError.None => null,
            PurchaseError.NotConfigured => "not_configured",
            PurchaseError.OtherAccount => "other_account",
            _ => "invalid"
        };

        return Ok(new PurchaseResponse(error, EntitlementDto.From(result.Entitlement)));
    }
}
