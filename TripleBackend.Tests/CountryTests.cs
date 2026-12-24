using TripleBackend.Services;

/// <summary>
/// The two letters before a name: the SIM first, the address only without one, and nothing that
/// is not a country.
/// </summary>
public static class CountryTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Ulke kodu: once SIM, SIM yoksa adres ===");

        check("SIM kucuk harfle gelir, buyuk harfle saklanir", Countries.Normalize("tr") == "TR", "");
        check("bosluklar atilir", Countries.Normalize(" de ") == "DE", "");
        check("bos SIM ulke degil", Countries.Normalize("") is null && Countries.Normalize(null) is null, "");
        check("iki harften uzunu reddedilir", Countries.Normalize("TUR") is null, "");
        check("harf olmayan reddedilir", Countries.Normalize("1A") is null && Countries.Normalize("Çi") is null, "");
        check("bilinmeyen anlamindaki kodlar ulke degil", Countries.Normalize("XX") is null
            && Countries.Normalize("eu") is null && Countries.Normalize("T1") is null, "");

        check("SIM varsa adres sorulmaz", Countries.Choose("tr", "DE") == "TR", "");
        check("SIM yoksa adres", Countries.Choose("", "DE") == "DE", "");
        check("SIM bozuksa adres", Countries.Choose("xx", "NL") == "NL", "");
        check("ikisi de yoksa bos", Countries.Choose(null, null) is null, "");
    }
}
