using System.Globalization;
using System.Text;

namespace TripleBackend.Services;

public enum UsernameError
{
    None,
    TooShort,
    TooLong,
    InvalidCharacter,

    /// <summary>Letters from more than one writing system — see <see cref="Usernames"/>.</summary>
    MixedScripts,

    /// <summary>Claims to be part of the game or its staff.</summary>
    Reserved
}

/// <summary>
/// The outcome of checking a name. <paramref name="Username"/> is what gets stored and shown,
/// <paramref name="Normalized"/> is what uniqueness and lookup run on.
/// </summary>
public readonly record struct UsernameCheck(UsernameError Error, string Username, string Normalized)
{
    public bool Ok => Error == UsernameError.None;
}

/// <summary>
/// Checks and folds the name a player picks for themselves.
///
/// Every writing system is allowed — Arabic, Hebrew, CJK, Cyrillic, Greek, Turkish letters and
/// the rest — so the usual defence against lookalike names is not available: you cannot make
/// impersonation hard by narrowing the alphabet when the whole point is that every alphabet
/// works. What is done instead is to forbid *mixing* them. Latin "onur" and Cyrillic "оnur"
/// read identically on screen, and the second one only exists because two scripts were combined
/// in one word; a name written entirely in Cyrillic is a real name, not a disguise.
///
/// Japanese is the reason this is not simply "one script per name": ordinary Japanese mixes Han,
/// Hiragana and Katakana, so those three count as one system here. This follows the shape of
/// Unicode TR39's restriction levels without pulling in the whole specification.
/// </summary>
public static class Usernames
{
    public const int MinLength = 3;
    // Sixteen rather than twenty, and the reason is on screen rather than in the database. The
    // opponent's name is drawn beside the move counter during a match, in a box 160 units wide,
    // and a name has to fit it whole -- cutting one off with an ellipsis was tried and rejected.
    // Sixteen is the longest that fits at a readable size in the worst case anyone could
    // actually type: sixteen capital W's draw at 11pt, an ordinary sixteen letter name at 18 to
    // 20. Twenty W's do not fit at any size the eye can still read.
    //
    // Names already stored longer than this are left alone. The check runs when a name is
    // chosen, not when one is read, so an old name keeps working and only cannot be picked
    // again.
    public const int MaxLength = 16;

    //Names that would let a player pass themselves off as the game or someone running it. The
    //game's own names too: "Triple", and "Üçlü" in Turkish (30 September), with its unaccented
    //spelling. Compared after ToLowerInvariant, so each is written here in lower case.
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "admin", "administrator", "moderator", "mod", "staff", "support", "system",
        "official", "root", "triplecard", "server", "sistem", "yonetici", "destek",
        "triple", "üçlü", "uclu"
    };

    /// <summary>
    /// Validates a name and produces both forms. Order matters: normalise first so that two
    /// spellings of the same characters cannot pass different checks, then measure length,
    /// because a composed form and a decomposed one differ in length while being the same name.
    /// </summary>
    public static UsernameCheck Check(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new UsernameCheck(UsernameError.TooShort, "", "");

        // NFKC folds compatibility forms together: full-width Ａ and A, and the many
        // presentation variants, must not be separate names.
        string name = raw.Trim().Normalize(NormalizationForm.FormKC);

        int length = CountRunes(name);
        if (length < MinLength) return new UsernameCheck(UsernameError.TooShort, name, "");
        if (length > MaxLength) return new UsernameCheck(UsernameError.TooLong, name, "");

        var scripts = new HashSet<Script>();

        foreach (var rune in name.EnumerateRunes())
        {
            if (!IsAllowed(rune)) return new UsernameCheck(UsernameError.InvalidCharacter, name, "");

            var script = ScriptOf(rune);
            if (script != Script.Common) scripts.Add(script);
        }

        if (!ScriptsAgree(scripts)) return new UsernameCheck(UsernameError.MixedScripts, name, "");

        string normalized = name.ToLowerInvariant();

        if (Reserved.Contains(normalized)) return new UsernameCheck(UsernameError.Reserved, name, normalized);

        return new UsernameCheck(UsernameError.None, name, normalized);
    }

    /// <summary>
    /// Folds a name for lookup, without validating it. Used when searching for someone by the
    /// name they were given, which may have been typed in any case.
    /// </summary>
    public static string Fold(string raw) =>
        raw.Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant();

    /// <summary>
    /// Letters and digits only. No spaces, punctuation, emoji or control characters: a name is
    /// searched for, said out loud and drawn on one line of a scoreboard, and every one of
    /// those goes wrong with a space or a picture in the middle.
    /// </summary>
    private static bool IsAllowed(Rune rune)
    {
        var category = Rune.GetUnicodeCategory(rune);

        return category is UnicodeCategory.UppercaseLetter
            or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.OtherLetter
            or UnicodeCategory.ModifierLetter
            or UnicodeCategory.DecimalDigitNumber
            or UnicodeCategory.NonSpacingMark;   // Arabic and Indic vowel marks sit on letters
    }

    private enum Script
    {
        /// <summary>Digits and anything else that belongs to no single system.</summary>
        Common,
        Latin,
        Greek,
        Cyrillic,
        Hebrew,
        Arabic,
        Japanese,   // Han, Hiragana and Katakana together: ordinary Japanese uses all three
        Hangul,
        Devanagari,
        Thai,
        Armenian,
        Georgian,
        Other
    }

    /// <summary>
    /// Which writing system a character belongs to, by code point range. Ranges rather than a
    /// full script table: this only has to tell systems apart well enough to spot a name built
    /// out of two of them.
    /// </summary>
    private static Script ScriptOf(Rune rune)
    {
        int c = rune.Value;

        if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.DecimalDigitNumber && c < 0x0080)
            return Script.Common;

        return c switch
        {
            >= 0x0041 and <= 0x005A => Script.Latin,
            >= 0x0061 and <= 0x007A => Script.Latin,
            >= 0x00C0 and <= 0x024F => Script.Latin,
            >= 0x1E00 and <= 0x1EFF => Script.Latin,
            >= 0x0370 and <= 0x03FF => Script.Greek,
            >= 0x1F00 and <= 0x1FFF => Script.Greek,
            >= 0x0400 and <= 0x04FF => Script.Cyrillic,
            >= 0x0500 and <= 0x052F => Script.Cyrillic,
            >= 0x0530 and <= 0x058F => Script.Armenian,
            >= 0x0590 and <= 0x05FF => Script.Hebrew,
            >= 0x0600 and <= 0x06FF => Script.Arabic,
            >= 0x0750 and <= 0x077F => Script.Arabic,
            >= 0x08A0 and <= 0x08FF => Script.Arabic,
            >= 0xFB50 and <= 0xFDFF => Script.Arabic,
            >= 0xFE70 and <= 0xFEFF => Script.Arabic,
            >= 0x0900 and <= 0x097F => Script.Devanagari,
            >= 0x0E00 and <= 0x0E7F => Script.Thai,
            >= 0x10A0 and <= 0x10FF => Script.Georgian,
            >= 0x3040 and <= 0x309F => Script.Japanese,
            >= 0x30A0 and <= 0x30FF => Script.Japanese,
            >= 0x3400 and <= 0x4DBF => Script.Japanese,
            >= 0x4E00 and <= 0x9FFF => Script.Japanese,
            >= 0xF900 and <= 0xFAFF => Script.Japanese,
            // Extensions B through F. Rare characters, but real names use them, and leaving
            // them out would make a name mixing one with a common character look like two
            // writing systems and be refused.
            >= 0x20000 and <= 0x2FA1F => Script.Japanese,
            >= 0x1100 and <= 0x11FF => Script.Hangul,
            >= 0xAC00 and <= 0xD7AF => Script.Hangul,
            >= 0x3130 and <= 0x318F => Script.Hangul,
            _ => Script.Other
        };
    }

    /// <summary>
    /// One writing system, or none at all — a name made only of digits has no script and is
    /// allowed. Chinese and Korean names commonly carry Han characters, so Hangul alongside
    /// Japanese is accepted for the same reason the three Japanese scripts are.
    /// </summary>
    private static bool ScriptsAgree(HashSet<Script> scripts)
    {
        if (scripts.Count <= 1) return true;

        return scripts.Count == 2 && scripts.Contains(Script.Hangul) && scripts.Contains(Script.Japanese);
    }

    /// <summary>
    /// Length in characters as a person would count them, not UTF-16 units: an emoji or a CJK
    /// extension character takes two units, and a twenty-unit limit would cut such a name in half.
    /// </summary>
    private static int CountRunes(string text)
    {
        int count = 0;
        foreach (var _ in text.EnumerateRunes()) count++;
        return count;
    }
}
