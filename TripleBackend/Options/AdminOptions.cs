namespace TripleBackend.Options;

/// <summary>
/// The accounts that may see what other players cannot: today, who is online by name. The
/// user's own address (10 October). The game hides the online count from everyone else
/// already, but that is the game; a list of names has to be refused by the server, so the
/// check lives here rather than trusting the client.
/// </summary>
public class AdminOptions
{
    public const string SectionName = "Admin";

    /// <summary>Compared without regard to case against the account's e-mail address.</summary>
    public string[] Emails { get; set; } = [];
}
