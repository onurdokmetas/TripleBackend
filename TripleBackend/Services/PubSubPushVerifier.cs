using Google.Apis.Auth;
using Microsoft.Extensions.Options;
using TripleBackend.Options;

namespace TripleBackend.Services;

public interface IPubSubPushVerifier
{
    /// <summary>False when real-time notifications are not set up; the endpoint then does not exist.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// True when the request's bearer token was signed by Google for this endpoint, as the
    /// service account the push subscription was told to use.
    /// </summary>
    Task<bool> VerifyAsync(string? authorizationHeader);
}

/// <summary>
/// The push endpoint is open to the internet, so the token Pub/Sub attaches is the only thing
/// that says a message came from Google: signature against Google's keys, issuer, expiry,
/// audience, and the service account's address. Any other Google-signed token -- a player's
/// sign-in token, say -- has another audience or another e-mail and is refused.
/// </summary>
public sealed class PubSubPushVerifier(
    IOptions<GooglePlayOptions> options,
    ILogger<PubSubPushVerifier> logger) : IPubSubPushVerifier
{
    private readonly GooglePlayOptions _options = options.Value;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.RtdnAudience) && !string.IsNullOrWhiteSpace(_options.RtdnServiceAccount);

    public async Task<bool> VerifyAsync(string? authorizationHeader)
    {
        if (!IsConfigured) return false;

        const string prefix = "Bearer ";
        if (authorizationHeader is null || !authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Play notification without a bearer token");
            return false;
        }

        try
        {
            var payload = await GoogleJsonWebSignature.ValidateAsync(
                authorizationHeader[prefix.Length..].Trim(),
                new GoogleJsonWebSignature.ValidationSettings { Audience = [_options.RtdnAudience] });

            if (!payload.EmailVerified
                || !string.Equals(payload.Email, _options.RtdnServiceAccount, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Play notification token from an unexpected account: {Email}", payload.Email);
                return false;
            }

            return true;
        }
        // Not only InvalidJwtException: a token that is not even JSON inside throws the JSON
        // library's own exception (seen on the test server, 3 October). Anything that cannot be
        // checked is refused, rather than answered with a 500 that Pub/Sub would retry.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Play notification with an invalid token: {Reason}", ex.Message);
            return false;
        }
    }
}
