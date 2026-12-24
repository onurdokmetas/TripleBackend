namespace TripleBackend.Services;

/// <summary>
/// The three values of the chat setting, as the settings screen offers them.
///
/// The user's decision: "on" talks to anyone in a match; "friends" only when the opponent is a
/// friend; "off" nowhere. Messages between friends work in both of the first two -- the setting
/// only has to be something other than off, on both sides.
/// </summary>
public static class ChatModes
{
    public const string On = "on";
    public const string FriendsOnly = "friends";
    public const string Off = "off";

    public static bool IsValid(string? mode) => mode is On or FriendsOnly or Off;

    /// <summary>Whether this setting lets messages between friends through.</summary>
    public static bool AllowsFriendMessages(string? mode) => mode != Off;
}
