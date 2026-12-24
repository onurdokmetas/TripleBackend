using TripleBackend.Services;

/// <summary>
/// Rakibe yalnizca ilk ad gidiyor. Soyadin hicbir girdide sizmamasi onemli, cunku rastgele
/// eslesilen bir yabanciya gosteriliyor.
///
/// Ikinci is: adi istemcinin cizebilecegi hale getirmek. Istemcinin cizicisi cihazda olculdu ve
/// karakterleri dizedeki sirayla, soldan saga koyuyor; sagdan sola yazilari cevirmiyor, Arapca
/// harfleri birlestirmiyor. Dolayisiyla sunucu hazir dizilmis metin gonderiyor.
/// </summary>
public static class DisplayNameTests
{
    public static void Run(Action<string, bool, string> check)
    {
        static string Hex(string s) => string.Join(" ", s.Select(c => ((int)c).ToString("X4")));

        Console.WriteLine();
        Console.WriteLine("=== Rakibe yalnizca on ad gidiyor ===");
        {
            check("ad soyaddan yalnizca ad",
                DisplayNames.FirstNameOnly("Onur Dokmetas") == "Onur",
                DisplayNames.FirstNameOnly("Onur Dokmetas"));

            check("uc parcali isimde de tek kelime",
                DisplayNames.FirstNameOnly("Ayse Nur Yilmaz") == "Ayse",
                DisplayNames.FirstNameOnly("Ayse Nur Yilmaz"));

            check("tek kelimelik isim oldugu gibi kalir",
                DisplayNames.FirstNameOnly("Onur") == "Onur",
                DisplayNames.FirstNameOnly("Onur"));

            check("bastaki ve sondaki bosluklar kirpilir",
                DisplayNames.FirstNameOnly("  Onur  Dokmetas  ") == "Onur",
                "[" + DisplayNames.FirstNameOnly("  Onur  Dokmetas  ") + "]");

            check("sekme de ayirici sayilir",
                DisplayNames.FirstNameOnly("Onur\tDokmetas") == "Onur",
                DisplayNames.FirstNameOnly("Onur\tDokmetas"));

            check("bolunmez bosluk da ayirici sayilir",
                DisplayNames.FirstNameOnly("Onur\u00A0Dokmetas") == "Onur",
                DisplayNames.FirstNameOnly("Onur\u00A0Dokmetas"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Ad yoksa bos donuyor ===");
        {
            // Istemci bos adi hic gostermiyor; buradan "null" ya da bosluk donmesi ekranda
            // bos bir kutu birakirdi.
            check("null bos doner", DisplayNames.FirstNameOnly(null) == "", "");
            check("bos metin bos doner", DisplayNames.FirstNameOnly("") == "", "");
            check("yalnizca bosluk bos doner", DisplayNames.FirstNameOnly("   ") == "", "");
            check("bos ad bos gorunur", DisplayNames.ForOpponent(null) == "", "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Turkce harfler oldugu gibi gidiyor ===");
        {
            // Eskiden burada bir katlama vardi: oyunun pixel fontu diakritik tasimiyordu ve
            // Unity cizemedigi glifi hic cizmedigi icin "Sukran" ekrana "kran" olarak
            // dusuyordu, o yuzden sunucu adi ASCII'ye indiriyordu. Oyun Nunito'ya gecti,
            // Nunito bu harfleri tasiyor, dolayisiyla katlama yalnizca yazimi bozardi.
            check("Sukran gercek harfleriyle geliyor",
                DisplayNames.ForOpponent("\u015E\u00FCkran") == "\u015E\u00FCkran",
                DisplayNames.ForOpponent("\u015E\u00FCkran"));

            check("noktasiz i ve noktali I korunuyor",
                DisplayNames.ForOpponent("I\u015F\u0131l") == "I\u015F\u0131l",
                DisplayNames.ForOpponent("I\u015F\u0131l"));

            check("butun turkce harfler korunuyor",
                DisplayNames.ForOpponent("\u00E7\u011F\u0131\u00F6\u015F\u00FC\u00C7\u011E\u0130\u00D6\u015E\u00DC")
                    == "\u00E7\u011F\u0131\u00F6\u015F\u00FC\u00C7\u011E\u0130\u00D6\u015E\u00DC",
                DisplayNames.ForOpponent("\u00E7\u011F\u0131\u00F6\u015F\u00FC\u00C7\u011E\u0130\u00D6\u015E\u00DC"));

            check("ascii isim degismiyor",
                DisplayNames.ForOpponent("Onur") == "Onur",
                DisplayNames.ForOpponent("Onur"));

            check("turkce olmayan aksanlar da korunuyor",
                DisplayNames.ForOpponent("Jos\u00E9") == "Jos\u00E9",
                DisplayNames.ForOpponent("Jos\u00E9"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Latin disi yazilar artik atilmiyor ===");
        {
            // Eski surum ASCII disindaki her seyi dusuruyordu. Istemci sistem fontuna
            // dusebildigi icin bu artik yanlis olurdu: cizilebilecek adlar atilmis olurdu.
            check("cince oldugu gibi kaliyor",
                DisplayNames.ForOpponent("\u4E2D\u6587") == "\u4E2D\u6587",
                Hex(DisplayNames.ForOpponent("\u4E2D\u6587")));

            check("kiril oldugu gibi kaliyor",
                DisplayNames.ForOpponent("\u0418\u0432\u0430\u043D \u041F\u0435\u0442\u0440\u043E\u0432") == "\u0418\u0432\u0430\u043D",
                Hex(DisplayNames.ForOpponent("\u0418\u0432\u0430\u043D \u041F\u0435\u0442\u0440\u043E\u0432")));

            // Kiril kisa i, i + kisa isareti olarak ayrisir. Katlama her seye uygulansaydi
            // isaret atilir ve harf baska bir harfe donerdi.
            check("kiril kisa i bozulmuyor",
                DisplayNames.ForOpponent("\u0419") == "\u0419",
                Hex(DisplayNames.ForOpponent("\u0419")));
        }

        Console.WriteLine();
        Console.WriteLine("=== Ibranice ters cevriliyor ===");
        {
            // Cizici sagdan sola dizmiyor, harfleri dizedeki sirayla soldan saga koyuyor.
            // Ibranice harfler birlesmedigi icin tek eksik yon.
            check("sara ters cevrilmis geliyor",
                DisplayNames.ForOpponent("\u05E9\u05E8\u05D4") == "\u05D4\u05E8\u05E9",
                Hex(DisplayNames.ForOpponent("\u05E9\u05E8\u05D4")));

            check("ibranice tespit ediliyor", DisplayNames.ContainsHebrew("\u05E9\u05E8\u05D4"), "");
            check("latin ibranice sayilmiyor", DisplayNames.ContainsHebrew("Sukran") == false, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Arapca once sekilleniyor sonra ters cevriliyor ===");
        {
            // Cihazda dogru gorunen dizi buydu: sekillendirilmis harfler, ters cevrilmis.
            var name = DisplayNames.ForOpponent("\u0645\u062D\u0645\u062F");

            check("muhammed dogru diziliyor",
                name == "\uFEAA\uFEE4\uFEA4\uFEE3", Hex(name));

            check("cikti ham harf birakmiyor",
                ArabicShaping.ContainsArabic(name) == false, Hex(name));
        }

        Console.WriteLine();
        Console.WriteLine("=== Once kesiliyor sonra diziliyor ===");
        {
            check("turkce ad soyadindan yalnizca ad",
                DisplayNames.ForOpponent("\u015E\u00FCkran Dokmetas") == "\u015E\u00FCkran",
                DisplayNames.ForOpponent("\u015E\u00FCkran Dokmetas"));

            // Sira onemli: dizme adimi sagdan sola adlari ters ceviriyor. Once ters cevrilseydi
            // "ilk kelime" ters cevrilmis dizenin basi, yani soyad olurdu.
            var arabicFull = DisplayNames.ForOpponent("\u0645\u062D\u0645\u062F \u0639\u0644\u064A");

            check("arapca ad soyadindan yalnizca ad",
                arabicFull == "\uFEAA\uFEE4\uFEA4\uFEE3", Hex(arabicFull));

            var hebrewFull = DisplayNames.ForOpponent("\u05E9\u05E8\u05D4 \u05DB\u05D4\u05DF");

            check("ibranice ad soyadindan yalnizca ad",
                hebrewFull == "\u05D4\u05E8\u05E9", Hex(hebrewFull));
        }
    }
}
