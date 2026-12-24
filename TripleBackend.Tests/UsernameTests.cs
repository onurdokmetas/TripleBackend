using TripleBackend.Services;

/// <summary>
/// Names players pick for themselves. Two things are being pinned down: that every writing
/// system is usable, and that they cannot be combined — which is the whole defence against one
/// player dressing up as another, since narrowing the alphabet is not an option here.
/// </summary>
public static class UsernameTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Her yazi sistemi kabul ediliyor ===");
        {
            Accept(check, "onur", "latin");
            Accept(check, "Şükran", "turkce diakritik");          // Şükran
            Accept(check, "максим", "kiril"); // максим
            Accept(check, "γιώργος", "yunan");
            Accept(check, "דוד", "ibranice");               // דוד
            Accept(check, "محمد", "arapca");           // محمد
            Accept(check, "中文名", "han");
            Accept(check, "さくら", "hiragana");
            Accept(check, "한국어", "hangul");
            Accept(check, "player42", "harf ve rakam");
        }

        Console.WriteLine();
        Console.WriteLine("=== Japonca uc yaziyi birlikte kullanabilir ===");
        {
            // Gunluk Japonca'da kanji, hiragana ve katakana ayni kelimede bulunur; bunu
            // yasaklamak dili yasaklamak olurdu.
            Accept(check, "サッカー好き", "katakana + han + hiragana");
        }

        Console.WriteLine();
        Console.WriteLine("=== Yazi sistemleri karistirilamaz ===");
        {
            // Kiril 'о' ile latin harfleri: ekranda "onur" ile ayirt edilemez.
            Reject(check, "оnur", UsernameError.MixedScripts, "kiril o + latin");
            Reject(check, "admіn", UsernameError.MixedScripts, "kiril i + latin");
            Reject(check, "onurד", UsernameError.MixedScripts, "latin + ibranice");
        }

        Console.WriteLine();
        Console.WriteLine("=== Uzunluk ve karakter kurallari ===");
        {
            Reject(check, "ab", UsernameError.TooShort, "iki harf");
            Reject(check, "", UsernameError.TooShort, "bos");
            Reject(check, null, UsernameError.TooShort, "null");
            Reject(check, new string('a', 17), UsernameError.TooLong, "17 harf");
            Accept(check, new string('a', 16), "tam 16 harf");

            Reject(check, "onur dokmetas", UsernameError.InvalidCharacter, "bosluk");
            Reject(check, "onur!", UsernameError.InvalidCharacter, "noktalama");
            Reject(check, "onur❤", UsernameError.InvalidCharacter, "emoji");
            Reject(check, "on\nur", UsernameError.InvalidCharacter, "ortada satir sonu");

            // Bastaki ve sondaki bosluk kirpiliyor: bir istemcinin fazladan gonderdigi satir
            // sonu adin kendisi hakkinda bir sey soylemiyor.
            check("bastaki ve sondaki bosluk kirpiliyor", Usernames.Check("  onur\n").Username == "onur",
                Usernames.Check("  onur\n").Username);
        }

        Console.WriteLine();
        Console.WriteLine("=== Uzunluk kod noktasiyla olculuyor ===");
        {
            // CJK genisletme karakterleri UTF-16'da iki birim tutar. Sinir birimle olculseydi
            // on karakterlik bir ad yirmi birim sayilir ve on alti sinirinda reddedilirdi.
            string ten = string.Concat(Enumerable.Repeat("𠀋", 10));
            check("10 genis karakter kabul", Usernames.Check(ten).Ok, ten.Length + " utf-16 birim");

            string twentyOne = string.Concat(Enumerable.Repeat("𠀋", 21));
            var tooLong = Usernames.Check(twentyOne);
            check("21 genis karakter cok uzun", tooLong.Error == UsernameError.TooLong,
                tooLong.Error.ToString());

            // Genisletme bloklarindaki karakterler de Han sayilir; yoksa yaygin bir karakterle
            // birlikte kullanildiginda iki ayri yazi sistemi gibi gorunup reddedilirdi.
            check("genisletme karakteri han ile karisabilir", Usernames.Check("中𠀋文").Ok,
                Usernames.Check("中𠀋文").Error.ToString());
        }

        Console.WriteLine();
        Console.WriteLine("=== Ayni ad iki kez alinamaz ===");
        {
            // Karsilastirma katlanmis hal uzerinden: buyuk-kucuk fark yaratmamali.
            check("buyuk ve kucuk hal ayni ada katlanir",
                Usernames.Check("ONUR").Normalized == Usernames.Check("onur").Normalized,
                Usernames.Check("ONUR").Normalized);

            check("yazildigi hal korunuyor", Usernames.Check("ONUR").Username == "ONUR",
                Usernames.Check("ONUR").Username);

            // NFKC: tam genislikteki latin harfler normal hallerine katlanir.
            check("tam genislik latin katlaniyor",
                Usernames.Check("ｏｎｕｒ").Normalized == "onur",
                Usernames.Check("ｏｎｕｒ").Normalized);

            check("Fold ayni sonucu veriyor", Usernames.Fold("ONUR") == "onur", Usernames.Fold("ONUR"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Yetki taklidi eden adlar kapali ===");
        {
            Reject(check, "admin", UsernameError.Reserved, "admin");
            Reject(check, "ADMIN", UsernameError.Reserved, "buyuk harfle de kapali");
            Reject(check, "triplecard", UsernameError.Reserved, "oyunun adi");
            Reject(check, "Triple", UsernameError.Reserved, "oyunun yeni adi");
            Reject(check, "Üçlü", UsernameError.Reserved, "oyunun Turkce adi");
            Reject(check, "ÜÇLÜ", UsernameError.Reserved, "Turkce adi buyuk harfle");
            Reject(check, "uclu", UsernameError.Reserved, "Turkce adi aksansiz");
            Reject(check, "yonetici", UsernameError.Reserved, "turkcesi");
            Accept(check, "admiral", "yasakli kelimeyle baslayan gecerli ad");
        }

        Console.WriteLine();
        Console.WriteLine("=== Ad ekrana dizilmis halde gidiyor ===");
        {
            // Istemci legacy UI.Text ile ciziyor: ne yon ceviriyor ne harf birlestiriyor, o
            // yuzden sunucu hazir dizilmis gonderiyor. Ayni yol rakip adinda kullaniliyordu.
            string arabic = DisplayNames.ForDisplay("محمد");
            check("arapca ad sekillendirilip ters cevriliyor",
                Hex(arabic) == "FEAA FEE4 FEA4 FEE3", Hex(arabic));

            string hebrew = DisplayNames.ForDisplay("דוד");
            check("ibranice ad ters cevriliyor", Hex(hebrew) == "05D3 05D5 05D3", Hex(hebrew));

            check("latin ad degismiyor", DisplayNames.ForDisplay("Onur") == "Onur",
                DisplayNames.ForDisplay("Onur"));
            check("kiril ad degismiyor",
                DisplayNames.ForDisplay("макс") == "макс",
                "degismedi");
        }
    }

    private static void Accept(Action<string, bool, string> check, string? name, string label)
    {
        var result = Usernames.Check(name);
        check(label + " kabul ediliyor", result.Ok, result.Ok ? result.Username : result.Error.ToString());
    }

    private static void Reject(Action<string, bool, string> check, string? name,
        UsernameError expected, string label)
    {
        var result = Usernames.Check(name);
        check(label + " reddediliyor", result.Error == expected, result.Error.ToString());
    }

    private static string Hex(string text) =>
        string.Join(" ", text.Select(c => ((int)c).ToString("X4")));
}
