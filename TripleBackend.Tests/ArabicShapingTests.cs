using TripleBackend.Services;

/// <summary>
/// Arapca harfler komsularina gore sekil degistiriyor ve istemcinin cizicisi bunu yapamiyor,
/// o yuzden sunucu yapiyor. Buradaki beklentiler cihazda dogrulanan ciktiyla ayni: telefonda
/// dogru gorunen dizi, sekillendirilmis harflerin ters cevrilmis hali oldu.
/// </summary>
public static class ArabicShapingTests
{
    public static void Run(Action<string, bool, string> check)
    {
        // Kodlar okunabilir kalsin diye: her harf U+XXXX olarak yaziliyor.
        static string Hex(string s) => string.Join(" ", s.Select(c => ((int)c).ToString("X4")));

        Console.WriteLine();
        Console.WriteLine("=== Arapca harfler komsusuna gore sekilleniyor ===");
        {
            // Muhammed: mim, ha, mim, dal. Ilk harf basta, ikisi ortada, dal sonda.
            // Dal geriye baglanir ama ileriye baglanmaz, o yuzden son harf "final".
            var shaped = ArabicShaping.Shape("\u0645\u062D\u0645\u062F");

            check("mim-ha-mim-dal dogru sekilleri aliyor",
                shaped == "\uFEE3\uFEA4\uFEE4\uFEAA", Hex(shaped));
        }

        Console.WriteLine();
        Console.WriteLine("=== Ileriye baglanmayan harfler zinciri kesiyor ===");
        {
            // Dal, elif ve re yalnizca kendinden oncekine baglanir. Ucu de yalniz kalir.
            var shaped = ArabicShaping.Shape("\u062F\u0627\u0631");

            check("dal-elif-re hepsi yalniz sekil",
                shaped == "\uFEA9\uFE8D\uFEAD", Hex(shaped));
        }

        Console.WriteLine();
        Console.WriteLine("=== Lam-elif tek sekle donusuyor ===");
        {
            // Lam'dan sonra elif gelince ikisi ekranda tek bir sekil olur; Arapca'da bunu iki
            // ayri harf olarak yazmanin yolu yok.
            var alone = ArabicShaping.Shape("\u0644\u0627");
            check("basta lam-elif tek karakter", alone == "\uFEFB", Hex(alone));

            // Onunde bir harf varsa ayni ligatur baglanmis halini alir.
            var joined = ArabicShaping.Shape("\u0628\u0644\u0627");
            check("be + lam-elif baglaniyor", joined == "\uFE91\uFEFC", Hex(joined));

            check("lam-elif iki karakteri bir birime indiriyor",
                joined.Length == 2, "uzunluk=" + joined.Length);
        }

        Console.WriteLine();
        Console.WriteLine("=== Tek harf yalniz seklini aliyor ===");
        {
            check("tek mim yalniz sekil", ArabicShaping.Shape("\u0645") == "\uFEE1",
                Hex(ArabicShaping.Shape("\u0645")));
        }

        Console.WriteLine();
        Console.WriteLine("=== Harekeler dusuruluyor ===");
        {
            // Harekeler harfin ustune oturan birlesen isaretler. Metin birazdan ters cevrilecek
            // ve cizici bunlarin isaret oldugunu bilmiyor; birakilsalar yanlis harfin ustune
            // duserlerdi.
            var withMarks = ArabicShaping.Shape("\u0645\u064E\u062D\u0645\u062F");

            check("hareke sekillendirmeyi bozmuyor",
                withMarks == "\uFEE3\uFEA4\uFEE4\uFEAA", Hex(withMarks));
        }

        Console.WriteLine();
        Console.WriteLine("=== Arapca olmayan metin degismiyor ===");
        {
            check("arapca yok denince false", ArabicShaping.ContainsArabic("Sukran") == false, "");
            check("arapca var denince true", ArabicShaping.ContainsArabic("\u0645\u062D\u0645\u062F"), "");
            check("bos girdi bos doner", ArabicShaping.Shape(null) == "", "");
        }
    }
}
