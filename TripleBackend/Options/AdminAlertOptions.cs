namespace TripleBackend.Options;

/// <summary>
/// Where the admin's phone hears that somebody is playing. The user's request (29 October):
/// with few players, two of them in the queue at different times never meet, so the admin
/// wants to know when someone opens the game or starts waiting, and come and play them.
///
/// Sent to ntfy, an app on the admin's phone, rather than from the game itself: a notification
/// from the game needs Firebase, which the user chose not to add. The topic is the only thing
/// standing between the messages and anyone else, so the URL is a secret and lives in the
/// environment file, not here. Empty, nothing is sent -- the test server has none.
/// </summary>
public class AdminAlertOptions
{
    public const string SectionName = "AdminAlerts";

    /// <summary>The topic's full address, https://ntfy.sh/&lt;secret topic&gt;.</summary>
    public string? NtfyUrl { get; set; }

    /// <summary>
    /// One "opened the game" per player in this long. Android cuts a backgrounded game's
    /// connection after a few seconds, so a player glancing at another app comes back as a new
    /// connection every time.
    /// </summary>
    public int OnlineQuietMinutes { get; set; } = 30;

    /// <summary>
    /// One "waiting" per player in this long. A player whose connection dropped is put back in
    /// the queue when it returns, which is not news.
    /// </summary>
    public int QueueQuietMinutes { get; set; } = 5;
}
