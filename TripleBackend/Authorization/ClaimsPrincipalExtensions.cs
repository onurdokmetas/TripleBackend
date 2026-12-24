using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace TripleBackend.Authorization;

public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Reads our own user id out of the token. JwtBearer remaps "sub" to ClaimTypes.NameIdentifier
    /// unless that mapping is turned off, so both spellings are checked.
    /// </summary>
    public static Guid? GetUserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
                    ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);

        return Guid.TryParse(value, out var id) ? id : null;
    }
}
