using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

public sealed class FacebookSignInRequest
{
    /// <summary>The access token Facebook Login produced on the device.</summary>
    [Required]
    public string AccessToken { get; set; } = "";
}

public sealed class GoogleSignInRequest
{
    /// <summary>
    /// The ID token produced by Google Sign-In on the device. Not an access token.
    /// </summary>
    [Required]
    public string IdToken { get; set; } = "";
}

/// <summary>
/// What the client is told about membership. <paramref name="IsMember"/> is the real answer
/// and decides one thing: whether ads are shown.
///
/// <paramref name="HasAccess"/> is always true and is only still on the wire so that builds
/// already installed keep working — they read it, and refuse to open multiplayer when it is
/// false. It can go once no such build is in anyone's hands.
/// </summary>
public sealed record EntitlementDto(bool HasAccess, bool IsMember, DateTimeOffset? ExpiresAt)
{
    public static EntitlementDto From(Entitlement entitlement) =>
        new(true, entitlement.IsMember, entitlement.ExpiresAt);
}

/// <summary>
/// What a sign-in hands back. <paramref name="RefreshToken"/> is the raw value and this
/// response is the only place it ever appears: the server keeps a hash of it and cannot
/// reproduce it, so a client that loses it has to sign in again.
/// </summary>
public sealed record SignInResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    Guid UserId,
    string? Email,
    string? DisplayName,
    EntitlementDto Entitlement,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

public sealed class RefreshRequest
{
    [Required]
    public string RefreshToken { get; set; } = "";
}

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    IGoogleTokenVerifier googleVerifier,
    IFacebookTokenVerifier facebookVerifier,
    IUserService users,
    ITokenService tokens,
    IRefreshTokenService refreshTokens,
    IEntitlementService entitlements,
    ILogger<AuthController> logger) : ControllerBase
{
    /// <summary>
    /// Exchanges a Google ID token for our own JWT, plus a refresh token to renew it with.
    ///
    /// This is the only call that needs Google, and it is meant to happen once per install.
    /// It used to be the only way to renew as well -- the idea being that the device could
    /// quietly ask Google for a new ID token -- but nothing on the client could do that
    /// without showing the account chooser, so in practice a player was sent through a
    /// sign-in screen every twelve hours. See <see cref="Refresh"/>.
    /// </summary>
    [HttpPost("google")]
    [ProducesResponseType<SignInResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SignInWithGoogle(
        [FromBody] GoogleSignInRequest request,
        CancellationToken ct)
    {
        var identity = await googleVerifier.VerifyAsync(request.IdToken, ct);
        if (identity is null)
            return Unauthorized(new ProblemDetails { Title = "Invalid Google ID token" });

        var user = await users.UpsertFromGoogleAsync(identity, ct);
        var token = tokens.Create(user);
        var refresh = await refreshTokens.IssueAsync(user, ct);
        var entitlement = await entitlements.GetAsync(user.Id, ct);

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

    /// <summary>
    /// The same exchange for a Facebook Login access token. The account it lands on is the one
    /// this Facebook account used before, or else the one with the same verified address -- a
    /// player who signed in with Google and now uses Facebook with the same address is the same
    /// player, the user's rule -- or else a new one. See UserService.SignInAsync.
    /// </summary>
    [HttpPost("facebook")]
    [ProducesResponseType<SignInResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SignInWithFacebook(
        [FromBody] FacebookSignInRequest request,
        CancellationToken ct)
    {
        var identity = await facebookVerifier.VerifyAsync(request.AccessToken, ct);
        if (identity is null)
            return Unauthorized(new ProblemDetails { Title = "Invalid Facebook access token" });

        var user = await users.SignInAsync(identity, ct);

        logger.LogInformation("Facebook sign-in for {UserId}{Linked}{NoEmail}", user.Id,
            users.LastSignInLinked ? " (joined to the existing account by e-mail)" : "",
            string.IsNullOrWhiteSpace(identity.Email) ? " (no e-mail)" : "");

        var token = tokens.Create(user);
        var refresh = await refreshTokens.IssueAsync(user, ct);
        var entitlement = await entitlements.GetAsync(user.Id, ct);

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

    /// <summary>
    /// Trades a refresh token for a new access token and a new refresh token. Google is not
    /// involved, so this shows the player nothing: it is what makes a sign-in last.
    ///
    /// Deliberately anonymous. The expired access token is worthless here, and requiring one
    /// would mean the call could only be made during the window where it is not needed.
    ///
    /// Every failure answers 401 with the same body, whatever went wrong. The client has one
    /// thing to do about it -- sign in again -- and the difference between an unknown token,
    /// an expired one and a replayed one is the server's business. Reuse is logged as a
    /// warning by the service, which is the line worth watching.
    /// </summary>
    [HttpPost("refresh")]
    [ProducesResponseType<SignInResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest request, CancellationToken ct)
    {
        var result = await refreshTokens.RedeemAsync(request.RefreshToken, ct);

        if (!result.Succeeded)
        {
            logger.LogInformation("Refresh refused: {Reason}", result.Failure);
            return Unauthorized(new ProblemDetails { Title = "Refresh token is not usable" });
        }

        var user = result.User!;
        var token = tokens.Create(user);
        var entitlement = await entitlements.GetAsync(user.Id, ct);

        // Logged like a sign-in, because that is what it is from the account's point of view --
        // and because without it a working renewal is invisible: only refusals were logged, so
        // "is this working in the field" had no answer in the journal.
        logger.LogInformation("Refresh issued for {UserId}", user.Id);

        return Ok(new SignInResponse(
            token.Token,
            token.ExpiresAt,
            user.Id,
            user.Email,
            user.DisplayName,
            EntitlementDto.From(entitlement),
            result.Token!.Token,
            result.Token.ExpiresAt));
    }

    /// <summary>
    /// Signing out for real: the refresh token and its whole chain stop working. Without this
    /// a sign-out would only clear the device, leaving a credential alive on the server for
    /// three months.
    ///
    /// Answers 204 whether or not the token was found. A caller learning that some string is
    /// an unknown token is a probing tool, not a client, and the client has nothing to do
    /// differently either way.
    /// </summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout([FromBody] RefreshRequest request, CancellationToken ct)
    {
        await refreshTokens.RevokeAsync(request.RefreshToken, ct);
        return NoContent();
    }
}
