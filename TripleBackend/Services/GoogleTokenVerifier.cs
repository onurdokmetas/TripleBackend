using Google.Apis.Auth;
using Microsoft.Extensions.Options;
using TripleBackend.Options;

namespace TripleBackend.Services;

public sealed record GoogleIdentity(string Subject, string Email, string? Name, string? Picture);

public interface IGoogleTokenVerifier
{
    Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken ct);
}

public sealed class GoogleTokenVerifier(
    IOptions<GoogleOptions> options,
    ILogger<GoogleTokenVerifier> logger) : IGoogleTokenVerifier
{
    private readonly GoogleOptions _options = options.Value;

    public async Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idToken)) return null;

        try
        {
            // Checks the RS256 signature against Google's published keys, the issuer,
            // the expiry, and that the audience is one of our own client ids. Without
            // the audience check any Google-issued token would be accepted.
            var payload = await GoogleJsonWebSignature.ValidateAsync(
                idToken,
                new GoogleJsonWebSignature.ValidationSettings
                {
                    Audience = _options.ClientIds
                });

            if (!payload.EmailVerified)
            {
                logger.LogWarning("Rejected Google token for {Subject}: e-mail not verified", payload.Subject);
                return null;
            }

            return new GoogleIdentity(payload.Subject, payload.Email, payload.Name, payload.Picture);
        }
        catch (InvalidJwtException ex)
        {
            logger.LogWarning(ex, "Rejected invalid Google ID token");
            return null;
        }
    }
}
