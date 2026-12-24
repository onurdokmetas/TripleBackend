namespace TripleBackend.Models;

/// <summary>
/// How long one install spent in one part of the game on one day.
///
/// The user's request (10 October), for after launch: "oyuncuların oyunun hangi kısmında zaman
/// geçirdiklerini görebilmek istiyorum. multiplayer mı practice modu mu yoksa kartlar kapalı tek
/// oyuncu mu." Games against the computer never reach the server, so the game counts the time
/// itself and sends the day's totals; see UsageService.
///
/// One row per install, day and mode. The game always sends the whole day so far, so a row is
/// overwritten rather than added to, and sending the same day twice -- a retry, a send cut short
/// -- changes nothing.
/// </summary>
public class UsageDay
{
    /// <summary>The same random id the error reports carry: one install, not one person.</summary>
    public string InstallId { get; set; } = "";

    /// <summary>The day in UTC, as the game counted it.</summary>
    public DateOnly Day { get; set; }

    /// <summary>One of <see cref="Services.UsageService.Modes"/>.</summary>
    public string Mode { get; set; } = "";

    /// <summary>Time in the mode with the game in front and the player there.</summary>
    public int Seconds { get; set; }

    /// <summary>How many times the mode was entered that day: a game started, a match joined.</summary>
    public int Entries { get; set; }

    /// <summary>The account, when the last send was signed in. Null once it is deleted.</summary>
    public Guid? UserId { get; set; }

    public User? User { get; set; }

    public string AppVersion { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
