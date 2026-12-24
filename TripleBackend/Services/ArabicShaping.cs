namespace TripleBackend.Services;

/// <summary>
/// Turns Arabic text into the joined letter shapes a renderer that cannot shape text needs.
///
/// Arabic letters change form depending on what sits next to them: a letter alone, at the start
/// of a run, in the middle, or at the end is four different glyphs. A text engine normally works
/// this out. Unity's legacy UI.Text does not -- it draws each character's isolated form in
/// string order -- so a name arrives on screen as a row of disconnected letters. Unicode keeps
/// the four shapes as separate characters in the Arabic Presentation Forms-B block, so the
/// server can pick them here and send something the client only has to draw.
///
/// This produces the shapes in logical order. Reversing for a left to right renderer is a
/// separate step and belongs to whoever is sending the text -- see DisplayNames.
/// </summary>
public static class ArabicShaping
{
    /// <summary>How a letter is allowed to connect to its neighbours.</summary>
    private enum Joining
    {
        /// <summary>Connects to nothing. Hamza, and anything that is not an Arabic letter.</summary>
        None,

        /// <summary>Attaches to the letter before it but never to the one after -- alef, dal, reh, waw.</summary>
        Right,

        /// <summary>Attaches on both sides. Most of the alphabet.</summary>
        Dual
    }

    private readonly record struct Forms(char Isolated, char Final, char Initial, char Medial, Joining Join);

    private static Forms Dual4(char isolated, char final, char initial, char medial)
        => new(isolated, final, initial, medial, Joining.Dual);

    //A right joining letter has no initial or medial shape; the two it does have stand in, so
    //the form picker below needs no special case for it.
    private static Forms Right2(char isolated, char final)
        => new(isolated, final, isolated, final, Joining.Right);

    private static Forms Alone(char isolated)
        => new(isolated, isolated, isolated, isolated, Joining.None);

    /// <summary>
    /// Every Arabic letter with its four shapes. The Presentation Forms-B block lists them in
    /// this order -- isolated, final, initial, medial -- which is why the codes run in runs of
    /// four for dual joining letters and in pairs for the rest.
    /// </summary>
    private static readonly Dictionary<char, Forms> Letters = new()
    {
        ['\u0621'] = Alone('\uFE80'),                                     // hamza
        ['\u0622'] = Right2('\uFE81', '\uFE82'),                          // alef madda
        ['\u0623'] = Right2('\uFE83', '\uFE84'),                          // alef hamza above
        ['\u0624'] = Right2('\uFE85', '\uFE86'),                          // waw hamza
        ['\u0625'] = Right2('\uFE87', '\uFE88'),                          // alef hamza below
        ['\u0626'] = Dual4('\uFE89', '\uFE8A', '\uFE8B', '\uFE8C'),       // yeh hamza
        ['\u0627'] = Right2('\uFE8D', '\uFE8E'),                          // alef
        ['\u0628'] = Dual4('\uFE8F', '\uFE90', '\uFE91', '\uFE92'),       // beh
        ['\u0629'] = Right2('\uFE93', '\uFE94'),                          // teh marbuta
        ['\u062A'] = Dual4('\uFE95', '\uFE96', '\uFE97', '\uFE98'),       // teh
        ['\u062B'] = Dual4('\uFE99', '\uFE9A', '\uFE9B', '\uFE9C'),       // theh
        ['\u062C'] = Dual4('\uFE9D', '\uFE9E', '\uFE9F', '\uFEA0'),       // jeem
        ['\u062D'] = Dual4('\uFEA1', '\uFEA2', '\uFEA3', '\uFEA4'),       // hah
        ['\u062E'] = Dual4('\uFEA5', '\uFEA6', '\uFEA7', '\uFEA8'),       // khah
        ['\u062F'] = Right2('\uFEA9', '\uFEAA'),                          // dal
        ['\u0630'] = Right2('\uFEAB', '\uFEAC'),                          // thal
        ['\u0631'] = Right2('\uFEAD', '\uFEAE'),                          // reh
        ['\u0632'] = Right2('\uFEAF', '\uFEB0'),                          // zain
        ['\u0633'] = Dual4('\uFEB1', '\uFEB2', '\uFEB3', '\uFEB4'),       // seen
        ['\u0634'] = Dual4('\uFEB5', '\uFEB6', '\uFEB7', '\uFEB8'),       // sheen
        ['\u0635'] = Dual4('\uFEB9', '\uFEBA', '\uFEBB', '\uFEBC'),       // sad
        ['\u0636'] = Dual4('\uFEBD', '\uFEBE', '\uFEBF', '\uFEC0'),       // dad
        ['\u0637'] = Dual4('\uFEC1', '\uFEC2', '\uFEC3', '\uFEC4'),       // tah
        ['\u0638'] = Dual4('\uFEC5', '\uFEC6', '\uFEC7', '\uFEC8'),       // zah
        ['\u0639'] = Dual4('\uFEC9', '\uFECA', '\uFECB', '\uFECC'),       // ain
        ['\u063A'] = Dual4('\uFECD', '\uFECE', '\uFECF', '\uFED0'),       // ghain
        ['\u0641'] = Dual4('\uFED1', '\uFED2', '\uFED3', '\uFED4'),       // feh
        ['\u0642'] = Dual4('\uFED5', '\uFED6', '\uFED7', '\uFED8'),       // qaf
        ['\u0643'] = Dual4('\uFED9', '\uFEDA', '\uFEDB', '\uFEDC'),       // kaf
        ['\u0644'] = Dual4('\uFEDD', '\uFEDE', '\uFEDF', '\uFEE0'),       // lam
        ['\u0645'] = Dual4('\uFEE1', '\uFEE2', '\uFEE3', '\uFEE4'),       // meem
        ['\u0646'] = Dual4('\uFEE5', '\uFEE6', '\uFEE7', '\uFEE8'),       // noon
        ['\u0647'] = Dual4('\uFEE9', '\uFEEA', '\uFEEB', '\uFEEC'),       // heh
        ['\u0648'] = Right2('\uFEED', '\uFEEE'),                          // waw
        ['\u0649'] = Right2('\uFEEF', '\uFEF0'),                          // alef maksura
        ['\u064A'] = Dual4('\uFEF1', '\uFEF2', '\uFEF3', '\uFEF4'),       // yeh
    };

    /// <summary>
    /// Lam followed by an alef is not two letters on screen but one shape, and Arabic has no
    /// way to write it as two. The pair collapses into a single unit that behaves like a right
    /// joining letter: it can attach to what came before it, never to what follows.
    /// </summary>
    private static readonly Dictionary<char, Forms> LamAlef = new()
    {
        ['\u0622'] = Right2('\uFEF5', '\uFEF6'),
        ['\u0623'] = Right2('\uFEF7', '\uFEF8'),
        ['\u0625'] = Right2('\uFEF9', '\uFEFA'),
        ['\u0627'] = Right2('\uFEFB', '\uFEFC'),
    };

    private const char Lam = '\u0644';

    /// <summary>True when the text has at least one letter from the Arabic block.</summary>
    public static bool ContainsArabic(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;

        foreach (var c in text)
            if (c >= '\u0600' && c <= '\u06FF') return true;

        return false;
    }

    /// <summary>
    /// Replaces every Arabic letter with the shape its neighbours call for, leaving anything
    /// that is not an Arabic letter where it is.
    ///
    /// Vowel marks are dropped rather than carried. They are combining characters that sit on
    /// the letter before them, and the text they belong to is about to be reversed for a
    /// renderer with no idea they are marks -- they would end up drawn on the wrong letter.
    /// Names from Google practically never carry them.
    /// </summary>
    public static string Shape(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";

        var letters = new List<char>(text.Length);

        foreach (var c in text)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                != System.Globalization.UnicodeCategory.NonSpacingMark)
                letters.Add(c);

        //Lam-alef pairs collapse first, so the joining pass sees one unit where the screen will
        //show one shape. Doing it afterwards would leave the alef looking for a neighbour that
        //is no longer a separate letter.
        var units = new List<Forms>(letters.Count);

        for (int i = 0; i < letters.Count; i++)
        {
            if (letters[i] == Lam && i + 1 < letters.Count
                && LamAlef.TryGetValue(letters[i + 1], out var ligature))
            {
                units.Add(ligature);
                i++;
                continue;
            }

            units.Add(Letters.TryGetValue(letters[i], out var forms) ? forms : Alone(letters[i]));
        }

        var shaped = new System.Text.StringBuilder(units.Count);

        for (int i = 0; i < units.Count; i++)
        {
            //A join needs both sides to agree: the neighbour has to be able to reach this way,
            //and this letter has to be able to reach back.
            bool joinsPrev = i > 0
                && units[i - 1].Join == Joining.Dual
                && units[i].Join != Joining.None;

            bool joinsNext = units[i].Join == Joining.Dual
                && i + 1 < units.Count
                && units[i + 1].Join != Joining.None;

            shaped.Append((joinsPrev, joinsNext) switch
            {
                (true, true) => units[i].Medial,
                (true, false) => units[i].Final,
                (false, true) => units[i].Initial,
                _ => units[i].Isolated
            });
        }

        return shaped.ToString();
    }
}
