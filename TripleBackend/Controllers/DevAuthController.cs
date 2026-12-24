using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

public sealed class DevSignInRequest
{
    /// <summary>
    /// Shared secret from Dev:LoginSecret. Without it the endpoint stays closed even
    /// outside production, because the test server is reachable over the open internet.
    /// </summary>
    [Required]
    public string Secret { get; set; } = "";

    [Required, EmailAddress]
    public string Email { get; set; } = "";

    public string? DisplayName { get; set; }
}

/// <summary>
/// Stand-in for Google Sign-In so the whole client flow can be exercised in the Unity
/// editor, where the native Google plugin does not run. Never available in production.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class DevAuthController(
    IUserService users,
    ITokenService tokens,
    IRefreshTokenService refreshTokens,
    IEntitlementService entitlements,
    IWebHostEnvironment environment,
    IConfiguration configuration,
    ILogger<DevAuthController> logger) : ControllerBase
{
    [HttpPost("dev")]
    [ProducesResponseType<SignInResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SignIn([FromBody] DevSignInRequest request, CancellationToken ct)
    {
        // Behaves as if the route does not exist, rather than advertising a disabled feature.
        if (environment.IsProduction()) return NotFound();

        var expected = configuration["Dev:LoginSecret"];
        if (string.IsNullOrWhiteSpace(expected))
        {
            logger.LogWarning("Dev login attempted but Dev:LoginSecret is not configured");
            return NotFound();
        }

        if (!CryptographicEquals(request.Secret, expected))
            return Unauthorized(new ProblemDetails { Title = "Invalid dev secret" });

        // Its own provider, and never a verified address: the address is whatever the request
        // says, and joining accounts by it would let anyone with the secret sign in as a real
        // player by typing their e-mail. The subject keeps the old "dev|" form, which is what the
        // accounts made before UserLogin existed were migrated with.
        var identity = new ExternalIdentity(
            LoginProviders.Dev,
            Subject: "dev|" + request.Email.ToLowerInvariant(),
            Email: request.Email,
            EmailVerified: false,
            Name: request.DisplayName ?? request.Email);

        var user = await users.SignInAsync(identity, ct);
        var token = tokens.Create(user);
        var refresh = await refreshTokens.IssueAsync(user, ct);
        var entitlement = await entitlements.GetAsync(user.Id, ct);

        logger.LogInformation("Dev login issued for {Email}", request.Email);

        return Ok(new SignInResponse(
            token.Token,
            token.ExpiresAt,
            user.Id,
            user.Email,
            user.DisplayName,
            EntitlementDto.From(entitlement),
            refresh.Token,
            refresh.ExpiresAt));
    }

    private static bool CryptographicEquals(string a, string b) =>
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(a),
            System.Text.Encoding.UTF8.GetBytes(b));
}
