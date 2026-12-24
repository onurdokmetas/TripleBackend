namespace TripleBackend.Services;

/// <summary>
/// How a line of chat is made safe to carry: cut to length and flattened. One place for match
/// chat and messages between friends -- the user's rule is that the two are the same length, and
/// two copies of the rule would be two chances for them to drift apart.
/// </summary>
public static class ChatText
{
    /// <summary>Enough for a sentence or two; the box that draws it holds two lines.</summary>
    public const int MaxLength = 200;

    /// <summary>
    /// Cut to length and flattened before it travels. The line breaks are not about the journal
    /// but about the other player's screen: the box that draws this decides where its lines
    /// break, and a newline arriving inside the text would take that decision away from it.
    /// </summary>
    public static string Clean(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "";

        var text = message.Length > MaxLength ? message[..MaxLength] : message;
        return text.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
