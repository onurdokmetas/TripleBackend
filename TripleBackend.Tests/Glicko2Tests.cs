using TripleBackend.Services;

/// <summary>
/// Pins down the rating arithmetic. The first block is Glickman's own worked example, which is
/// the only external check available: if that reproduces to two decimals, the implementation
/// is the published algorithm and not merely something that behaves plausibly.
///
/// The rest cover what this game actually leans on — above all that a draw between equals costs
/// nobody anything, which is the question that decided how draws are handled.
/// </summary>
public static class Glicko2Tests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Glickman'in referans ornegi ===");
        {
            // Makaledeki ornek tau = 0.5 kullaniyor, uretimdeki 0.3 degil.
            var player = new Rating(1500, 200, 0.06);

            RatingResult[] results =
            [
                new(new Rating(1400, 30, 0.06), 1.0),
                new(new Rating(1550, 100, 0.06), 0.0),
                new(new Rating(1700, 300, 0.06), 0.0)
            ];

            var after = Glicko2.Update(player, results, tau: 0.5);

            check("rating 1464.06", Near(after.Value, 1464.06, 0.01), after.Value.ToString("F2"));
            check("RD 151.52", Near(after.Deviation, 151.52, 0.01), after.Deviation.ToString("F2"));
            check("volatilite 0.05999", Near(after.Volatility, 0.05999, 0.00001), after.Volatility.ToString("F5"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Esit gucler berabere kalinca hicbir sey degismez ===");
        {
            var a = new Rating(1500, 200, 0.06);
            var after = Glicko2.Update(a, a, 0.5);

            // Beklenen skor tam 0.5 oldugu icin sapma sifir; ratingin kaymamasi bir
            // yuvarlama tesaduffu degil, dogrudan formulun sonucu.
            check("rating kipirdamiyor", Near(after.Value, 1500.0, 1e-9),
                (after.Value - 1500.0).ToString("E2"));
            check("beklenen skor 0.5", Near(Glicko2.ExpectedScore(a, a), 0.5, 1e-12),
                Glicko2.ExpectedScore(a, a).ToString("F6"));

            // Oynanan mac belirsizligi azaltir: rating durur, RD duser.
            check("RD dusuyor", after.Deviation < 200.0, after.Deviation.ToString("F1"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Guclu oyuncu zayifla berabere kalirsa kaybeder ===");
        {
            var strong = new Rating(1700, 60, 0.06);
            var weak = new Rating(1400, 60, 0.06);

            check("guclunun beklenen skoru yuksek", Glicko2.ExpectedScore(strong, weak) > 0.8,
                Glicko2.ExpectedScore(strong, weak).ToString("F3"));

            var strongAfter = Glicko2.Update(strong, weak, 0.5);
            var weakAfter = Glicko2.Update(weak, strong, 0.5);

            check("guclu kaybediyor", strongAfter.Value < strong.Value,
                (strongAfter.Value - strong.Value).ToString("F1"));
            check("zayif kazaniyor", weakAfter.Value > weak.Value,
                (weakAfter.Value - weak.Value).ToString("F1"));

            // Ayni RD'ye sahip iki oyuncu icin degisim buyuklugu simetrik olmali.
            double lost = strong.Value - strongAfter.Value;
            double gained = weakAfter.Value - weak.Value;
            check("kayip ve kazanc birbirinin aynasi", Near(lost, gained, 0.01),
                lost.ToString("F2") + " / " + gained.ToString("F2"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Galibiyet ve maglubiyet zit yonde ===");
        {
            var a = new Rating(1500, 100, 0.06);
            var b = new Rating(1500, 100, 0.06);

            var winner = Glicko2.Update(a, b, 1.0);
            var loser = Glicko2.Update(b, a, 0.0);

            check("kazanan yukseliyor", winner.Value > 1500.0, winner.Value.ToString("F1"));
            check("kaybeden dusuyor", loser.Value < 1500.0, loser.Value.ToString("F1"));

            double up = winner.Value - 1500.0;
            double down = 1500.0 - loser.Value;
            check("esit oyuncularda degisim simetrik", Near(up, down, 0.01),
                up.ToString("F2") + " / " + down.ToString("F2"));

            // Surpriz galibiyet, beklenen galibiyetten daha cok kazandirmali.
            var underdog = new Rating(1300, 100, 0.06);
            var favourite = new Rating(1700, 100, 0.06);

            double surprise = Glicko2.Update(underdog, favourite, 1.0).Value - underdog.Value;
            check("surpriz galibiyet daha cok kazandirir", surprise > up,
                surprise.ToString("F1") + " > " + up.ToString("F1"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Oynamayan oyuncunun belirsizligi artar ===");
        {
            var settled = new Rating(1600, 60, 0.06);
            var decayed = Glicko2.Decay(settled);

            check("rating degismiyor", Near(decayed.Value, 1600.0, 1e-12), decayed.Value.ToString("F1"));
            check("RD artiyor", decayed.Deviation > settled.Deviation, decayed.Deviation.ToString("F2"));

            // Bos sonuc listesi ayni sey demek: oynanmamis bir donem.
            var viaUpdate = Glicko2.Update(settled, ReadOnlySpan<RatingResult>.Empty);
            check("bos donem Decay ile ayni", Near(viaUpdate.Deviation, decayed.Deviation, 1e-12),
                viaUpdate.Deviation.ToString("F4"));

            // Ust sinir: sonsuza kadar buyumemeli, yoksa sonraki tek sonuc ratingi ucurur.
            var stale = new Rating(1600, 349.9, 0.06);
            for (int i = 0; i < 50; i++) stale = Glicko2.Decay(stale);

            check("RD baslangic degerini asmiyor", stale.Deviation <= Glicko2.DefaultDeviation,
                stale.Deviation.ToString("F2"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Yeni oyuncunun ratingi daha hizli oturur ===");
        {
            // Yuksek RD, sistemin oyuncu hakkinda az sey bildigi anlamina gelir; ayni sonuc
            // onu daha cok oynatmali.
            var fresh = Rating.Unrated;
            var settled = new Rating(1500, 60, 0.06);
            var opponent = new Rating(1500, 60, 0.06);

            double freshMove = Glicko2.Update(fresh, opponent, 1.0).Value - fresh.Value;
            double settledMove = Glicko2.Update(settled, opponent, 1.0).Value - settled.Value;

            check("yeni oyuncu daha cok hareket ediyor", freshMove > settledMove,
                freshMove.ToString("F1") + " > " + settledMove.ToString("F1"));
            check("baslangic degerleri 1500/350/0.06",
                fresh.Value == 1500.0 && fresh.Deviation == 350.0 && Near(fresh.Volatility, 0.06, 1e-12),
                fresh.ToString());
        }
    }

    private static bool Near(double actual, double expected, double tolerance) =>
        Math.Abs(actual - expected) <= tolerance;
}
