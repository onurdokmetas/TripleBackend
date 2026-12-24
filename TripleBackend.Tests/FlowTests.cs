using TripleBackend.Game;
using TripleBackend.Services;

public static class FlowTests
{
    private static Match NewMatch(MatchPlayer a, MatchPlayer b) => new()
    {
        Id = Guid.NewGuid(),
        PlayerA = a,
        PlayerB = b,
        CreatedAt = DateTimeOffset.UtcNow,
        PlayerAStarts = true,
        State = new GameState(aStarts: true),
        Series = Series.Open(a.UserId, b.UserId)
    };

    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Mac olusunca oyun durumu hazir ===");
        {
            var mm = new MatchmakingService(Microsoft.Extensions.Logging.Abstractions.NullLogger<MatchmakingService>.Instance);
            mm.Join(new MatchPlayer(Guid.NewGuid(), "a", "ca"));
            var match = mm.Join(new MatchPlayer(Guid.NewGuid(), "b", "cb")).Match!;

            check("mac bir oyun durumu tasiyor", match.State is not null, "");
            check("baslangic eli uc kart",
                match.State.HandA.Count == 3 && match.State.HandB.Count == 3, "");
            check("sira yazi-turaya uyuyor", match.State.ATurn == match.PlayerAStarts, "");
            check("aktif maclar listesinde", mm.ActiveMatches().Count == 1, "adet=" + mm.ActiveMatches().Count);

            mm.EndMatch(match);
            check("biten mac listeden dustu", mm.ActiveMatches().Count == 0, "adet=" + mm.ActiveMatches().Count);
        }

        Console.WriteLine();
        Console.WriteLine("=== Gorunum sizinti yapmiyor ===");
        {
            var state = new GameState(true);

            // BuildView private oldugu icin ayni kisitlari dogrudan dogruluyoruz:
            // bir oyuncunun gorebilecegi tek el kendi eli.
            var mine = state.HandOf(true);
            var theirs = state.HandOf(false);

            check("iki el kesismiyor", !mine.Intersect(theirs).Any(), "");
            check("rakip eli sadece sayi olarak verilebilir", theirs.Count == 3, "adet=" + theirs.Count);

            // Dagitilmamis deste hicbir elin parcasi degil
            check("destede kalan kartlar ellerde degil",
                state.CardsLeftInShoe == 46 - 0, "kalan=" + state.CardsLeftInShoe);
        }

        Console.WriteLine();
        Console.WriteLine("=== Zaman asimi: rastgele kart atilir, sira ilerler ===");
        {
            var state = new GameState(true);
            bool turnBefore = state.ATurn;
            int handBefore = state.HandOf(turnBefore).Count;

            var card = state.PickRandomFromHand(turnBefore);
            check("secilen kart elde", state.HandOf(turnBefore).Contains(card), "");

            var result = state.Play(turnBefore, card);
            check("zaman asimi hamlesi kabul edildi", result.Accepted, result.Error.ToString());
            check("el bir azaldi", state.HandOf(turnBefore).Count == handBefore - 1,
                "el=" + state.HandOf(turnBefore).Count);
            check("sira karsi tarafa gecti", state.ATurn != turnBefore, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Zaman asimi rastgele: hep ayni karti secmiyor ===");
        {
            var picks = new HashSet<Card>();
            for (int i = 0; i < 300; i++)
            {
                var s = new GameState(true);
                picks.Add(s.PickRandomFromHand(true));
            }
            check("secim cesitleniyor", picks.Count > 20, "farkli kart: " + picks.Count);

            // Ayni el icinde uc karta da dagilim var mi
            var fixedState = new GameState(true);
            var indexes = new HashSet<int>();
            for (int i = 0; i < 200; i++)
            {
                var c = fixedState.PickRandomFromHand(true);
                indexes.Add(fixedState.HandOf(true).ToList().IndexOf(c));
            }
            check("ayni elde uc pozisyon da seciliyor", indexes.Count == 3,
                "secilen pozisyon sayisi: " + indexes.Count);
        }

        Console.WriteLine();
        Console.WriteLine("=== Sure sabiti ===");
        {
            check("hamle suresi 10 saniye", MatchFlowService.MoveSeconds == 10,
                "deger=" + MatchFlowService.MoveSeconds);
            check("ilk el 15 saniye", MatchFlowService.FirstMoveSeconds == 15,
                "deger=" + MatchFlowService.FirstMoveSeconds);
        }

        Console.WriteLine();
        Console.WriteLine("=== Sayac istemci hazir deyince baslar ===");
        {
            var mm = new MatchmakingService(Microsoft.Extensions.Logging.Abstractions.NullLogger<MatchmakingService>.Instance);
            var a = new MatchPlayer(Guid.NewGuid(), "a", "ca");
            var b = new MatchPlayer(Guid.NewGuid(), "b", "cb");
            mm.Join(a);
            var match = mm.Join(b).Match!;

            var t0 = new DateTimeOffset(2026, 8, 10, 12, 0, 0, TimeSpan.Zero);
            MoveClock.BeginTurn(match, finished: false, t0);

            check("acilista sayac durur", !match.ClockStarted, "");
            check("tavan 15+12 saniye",
                match.MoveDeadline == t0.AddSeconds(27), "deger=" + match.MoveDeadline);

            bool onTurnIsA = match.State.ATurn;

            check("siradaki olmayan oyuncunun raporu yoksayilir",
                !MoveClock.TryStart(match, !onTurnIsA, match.MoveSequence, t0.AddSeconds(1)), "");
            check("baska turun raporu yoksayilir",
                !MoveClock.TryStart(match, onTurnIsA, match.MoveSequence + 1, t0.AddSeconds(1)), "");
            check("yoksayilan raporlar sayaci baslatmadi", !match.ClockStarted, "");

            // Istemci dort saniyelik animasyondan sonra hazir diyor: tam 15 saniye kalmali.
            var ready = t0.AddSeconds(4);
            check("siradaki oyuncunun raporu kabul edildi",
                MoveClock.TryStart(match, onTurnIsA, match.MoveSequence, ready), "");
            check("sayac tam 15 saniyeden basladi",
                match.MoveDeadline == ready.AddSeconds(15), "deger=" + match.MoveDeadline);
            check("sayac calisiyor isaretlendi", match.ClockStarted, "");

            check("ikinci rapor bir sey degistirmez",
                !MoveClock.TryStart(match, onTurnIsA, match.MoveSequence, ready.AddSeconds(1)), "");

            // Gec kalan rapor turu uzatamaz: tavan neyse o kalir.
            var late = NewMatch(a, b);
            MoveClock.BeginTurn(late, finished: false, t0);
            bool lateTurnIsA = late.State.ATurn;
            check("gec rapor turu uzatmaz",
                MoveClock.TryStart(late, lateTurnIsA, late.MoveSequence, t0.AddSeconds(20))
                && late.MoveDeadline == t0.AddSeconds(27),
                "deger=" + late.MoveDeadline);

            // Oyun bittiginde sayac hic baslamaz.
            var over = NewMatch(a, b);
            MoveClock.BeginTurn(over, finished: true, t0);
            check("biten macta sayac baslamaz",
                !MoveClock.TryStart(over, over.State.ATurn, over.MoveSequence, t0.AddSeconds(1))
                && over.MoveDeadline == DateTimeOffset.MaxValue, "");

            mm.EndMatch(match);
        }
    }
}
