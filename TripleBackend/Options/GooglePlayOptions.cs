namespace TripleBackend.Options;

/// <summary>
/// Where the server checks a Google Play purchase: the app, the one product it sells, and the
/// service account that is allowed to ask. The key file is a secret and lives next to the other
/// secrets in /etc/triplecard, pointed at from the environment file, never in appsettings.
///
/// Without a key file purchases cannot be checked; the endpoint then says so rather than
/// guessing, and nobody becomes a member by it.
/// </summary>
public class GooglePlayOptions
{
    public const string SectionName = "GooglePlay";

    public string PackageName { get; set; } = "site.triplecard.triplecard";

    /// <summary>
    /// The monthly membership, "reklamları kaldır" in the game. Created in Play Console (1 October) with this
    /// id and one base plan, "triplecardmembership", monthly (the user's choice, 30 September: monthly only).
    /// </summary>
    public string ProductId { get; set; } = "triplecard";

    /// <summary>Path of the service account's JSON key. Empty means not set up.</summary>
    public string ServiceAccountKeyFile { get; set; } = "";

    /// <summary>
    /// How long a subscription row is trusted before /api/me asks Google again. With real-time
    /// notifications set up a renewal or a cancellation arrives on its own; this stays as the net
    /// for one that never came.
    /// </summary>
    public int RefreshAfterMinutes { get; set; } = 60;

    /// <summary>
    /// Real-time developer notifications: Play publishes to a Pub/Sub topic, and a push
    /// subscription posts each message to /api/google/rtdn with a token Google signs. The token's
    /// audience must be this value -- set to the endpoint's own URL in the subscription -- and it
    /// must name <see cref="RtdnServiceAccount"/>. Either one empty turns the endpoint off: an
    /// address anyone can post to is not opened without the check.
    /// </summary>
    public string RtdnAudience { get; set; } = "";

    /// <summary>The service account the push subscription signs its tokens as.</summary>
    public string RtdnServiceAccount { get; set; } = "";
}
