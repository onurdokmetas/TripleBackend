using System.ComponentModel.DataAnnotations;

namespace TripleBackend.Options;

public class GoogleOptions
{
    public const string SectionName = "Google";

    /// <summary>
    /// Every OAuth client id allowed to produce tokens for us. Android, iOS and the
    /// editor each get their own id in the Google Cloud console, and an ID token is
    /// only accepted if its audience is one of these.
    /// </summary>
    [MinLength(1)]
    public string[] ClientIds { get; set; } = [];
}

public class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = "";

    [Required]
    public string Audience { get; set; } = "";

    /// <summary>
    /// HMAC signing key. Must be at least 32 bytes for HS256. Never commit a real
    /// value: use user-secrets locally and an environment variable in production.
    /// </summary>
    [Required, MinLength(32)]
    public string SigningKey { get; set; } = "";

    public int LifetimeHours { get; set; } = 12;

    /// <summary>
    /// Overrides <see cref="LifetimeHours"/> when set above zero. It exists to make the renewal
    /// path testable: with hours as the only unit, watching a silent refresh happen meant waiting
    /// half a day, which is long enough that nobody checks. Set it to a couple of minutes on the
    /// test server, sign in, and the next launch has to renew.
    ///
    /// Left at zero everywhere else. A short access token is not a security improvement here --
    /// the refresh token is what a thief would want -- so this is a testing knob, not a policy.
    /// </summary>
    public int LifetimeMinutes { get; set; }

    /// <summary>
    /// How long a refresh token lives. Long, because its whole job is that a player who comes
    /// back after a fortnight is not sent through a sign-in screen -- and short enough that an
    /// account nobody has opened in three months stops carrying a live credential.
    ///
    /// Sliding rather than absolute: every refresh issues a new token with a fresh span, so
    /// someone who plays weekly never reaches the end of it.
    /// </summary>
    public int RefreshLifetimeDays { get; set; } = 90;
}
