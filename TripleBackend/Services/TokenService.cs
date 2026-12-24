using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TripleBackend.Models;

namespace TripleBackend.Services;

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);

public interface ITokenService
{
    AccessToken Create(User user);
}

public sealed class TokenService(IOptions<Options.JwtOptions> options) : ITokenService
{
    private readonly Options.JwtOptions _options = options.Value;

    public AccessToken Create(User user)
    {
        var now = DateTimeOffset.UtcNow;

        // Minutes win when configured, so a test server can hand out a token that dies while
        // someone is watching. See JwtOptions.LifetimeMinutes.
        var expiresAt = _options.LifetimeMinutes > 0
            ? now.AddMinutes(_options.LifetimeMinutes)
            : now.AddHours(_options.LifetimeHours);

        Claim[] claims =
        [
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? ""),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("name", user.DisplayName ?? "")
        ];

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        return new AccessToken(new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}
