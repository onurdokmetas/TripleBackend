using System.Globalization;
using System.Text;

namespace TripleBackend.Services;

/// <summary>
/// Cuts a name down to what a randomly matched opponent is allowed to see, and puts it in the
/// form the game can actually draw.
///
/// Google hands us the full name and the account holder never chose to show it to a stranger,
/// so only the first word travels: enough to know who you are playing, without handing over a
/// surname. The full name stays in our own records. A nickname the player picks themselves
/// would be better still and would replace this outright.
///
/// The second job exists because the client draws names with Unity's legacy UI.Text, which was
/// measured on a device and does exactly one thing: it puts characters on screen in string
/// order, left to right. It does not reorder right to left scripts and it does not join Arabic
/// letters. Whatever the screen has to show, the server has to send already arranged. Glyph
/// coverage is not part of this -- Android substitutes a system font for anything the game's
/// own font lacks, so every script draws once it is arranged correctly.
/// </summary>
public static class DisplayNames
{
    /// <summary>
    /// The name as it should reach the other player: first word only, arranged for a renderer
    /// that lays text out left to right and joins nothing.
    ///
    /// The order of the two steps matters and is not interchangeable. Splitting happens first,
    /// because the arranging step reverses right to left names -- reversing before splitting
    /// would take the first word of a reversed string, which is the surname.
    /// </summary>
    public static string ForOpponent(string? name) => ForDisplay(FirstNameOnly(name));

    /// <summary>
    /// The first whitespace-separated word, or an empty string when there is no name. Splitting
    /// the display name is a heuristic -- Google's own "given_name" claim would be exact -- but
    /// it can only ever reveal less than the full name, which is the point.
    /// </summary>
    public static string FirstNameOnly(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";

        //Null separators split on every kind of whitespace, so double spaces, tabs and the
        //non-breaking spaces that turn up in pasted names all behave the same.
        var parts = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return parts.Length == 0 ? "" : parts[0];
    }

    /// <summary>
    /// Arranges one word so the client can draw it without understanding it.
    ///
    /// Only direction and joining are dealt with here, because those are the only two things
    /// the client's renderer gets wrong. Letters themselves are left alone:
    ///
    ///   Arabic  -- letters are replaced by their joined shapes and the word is reversed.
    ///   Hebrew  -- letters do not join, so reversing is all it needs.
    ///   Anything else -- sent exactly as it arrived.
    ///
    /// Latin accents used to be folded to plain letters here, because the game was drawn in a
    /// pixel font with 106 glyphs and no accented letter among them -- an unfoldable letter was
    /// drawn as nothing, which is how "Sukran" reached the screen as "kran". The game now uses
    /// Nunito, which carries Latin, Turkish and Cyrillic itself and hands anything else to the
    /// device's fonts, so folding would only be throwing away spelling the client can render.
    /// Turkish names now show with their real letters.
    /// </summary>
    public static string ForDisplay(string? word)
    {
        if (string.IsNullOrEmpty(word)) return "";

        if (ArabicShaping.ContainsArabic(word))
            return Reverse(ArabicShaping.Shape(word));

        if (ContainsHebrew(word))
            return Reverse(StripMarks(word));

        return word;
    }

    /// <summary>True when the word has at least one letter from the Hebrew block.</summary>
    public static bool ContainsHebrew(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;

        foreach (var c in text)
            if (c >= '\u0590' && c <= '\u05FF') return true;

        return false;
    }

    private static string StripMarks(string text)
    {
        var kept = new StringBuilder(text.Length);

        foreach (var c in text)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                kept.Append(c);

        return kept.ToString();
    }

    private static string Reverse(string text)
    {
        var chars = text.ToCharArray();
        Array.Reverse(chars);

        return new string(chars);
    }
}
