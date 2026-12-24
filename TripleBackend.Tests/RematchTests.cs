using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Game;
using TripleBackend.Services;

/// <summary>
/// A rematch needs both players to ask. These cover the agreement itself and the ways an
/// offer dies — the other side leaving, dropping, or the pair already having been used.
/// </summary>
public static class RematchTests
{
    private static RematchService NewService() => new(NullLogger<RematchService>.Instance);

    private static Match NewMatch(MatchPlayer a, MatchPlayer b, Series? series = null) => new()
    {
        Id = Guid.NewGuid(),
        PlayerA = a,
        PlayerB = b,
        CreatedAt = DateTimeOffset.UtcNow,
        PlayerAStarts = true,
        State = new GameState(aStarts: true),
        Series = series ?? Series.Open(a.UserId, b.UserId)
    };

    public static void Run(Action<string, bool, string> check)
    {
        var a = new MatchPlayer(Guid.NewGuid(), "a", "conn-a", "Oyuncu A");
        var b = new MatchPlayer(Guid.NewGuid(), "b", "conn-b", "Oyuncu B");

        Console.WriteLine();
        Console.WriteLine("=== Rematch iki tarafin da istemesini bekler ===");
        {
            var service = NewService();
            service.Open(NewMatch(a, b));

            var first = service.Request(a.UserId, "conn-a");
            check("ilk isteyen bekler", first.State == RematchState.Waiting, first.State.ToString());
            // 26 Eylul: bekleyen istek artik cifti tasiyor, cunku karsi tarafa "rakibiniz bir oyun
            // daha oynamak istiyor" denmesi gerekiyor. Seri yine yalniz hazir olunca geliyor.
            check("bekleyen istek cifti tasiyor, seriyi degil",
                first.PlayerA is not null && first.PlayerB is not null && first.Series is null, "");
            check("cift dogru iki oyuncu",
                first.PlayerA!.UserId == a.UserId && first.PlayerB!.UserId == b.UserId,
                first.PlayerA.Email + " / " + first.PlayerB.Email);

            var again = service.Request(a.UserId, "conn-a");
            check("ayni oyuncunun ikinci istegi hala bekler", again.State == RematchState.Waiting,
                again.State.ToString());

            var second = service.Request(b.UserId, "conn-b");
            check("iki taraf isteyince hazir", second.State == RematchState.Ready, second.State.ToString());
            check("iki oyuncu da dondu",
                second.PlayerA?.Email == "a" && second.PlayerB?.Email == "b",
                (second.PlayerA?.Email ?? "-") + " / " + (second.PlayerB?.Email ?? "-"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Anlasilan rematch bir kez kullanilir ===");
        {
            var service = NewService();
            service.Open(NewMatch(a, b));
            service.Request(a.UserId, "conn-a");
            service.Request(b.UserId, "conn-b");

            var after = service.Request(a.UserId, "conn-a");
            check("ikinci kez mac kurulamaz", after.State == RematchState.Unavailable, after.State.ToString());
        }

        Console.WriteLine();
        Console.WriteLine("=== Ana menuye donen teklifi dusurur ===");
        {
            var service = NewService();
            service.Open(NewMatch(a, b));
            service.Request(a.UserId, "conn-a");

            var toNotify = service.Cancel(b.UserId);
            check("bekleyen tarafa haber verilecek", toNotify?.Opponent.Email == "a",
                toNotify?.Opponent.Email ?? "-");
            check("iptal seriyi de geri veriyor", toNotify?.Series is not null, "");

            var afterCancel = service.Request(a.UserId, "conn-a");
            check("iptalden sonra rematch yok", afterCancel.State == RematchState.Unavailable,
                afterCancel.State.ToString());
            check("iptal iki tarafi da temizler", service.Cancel(a.UserId) is null, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Hic istemeyen tarafa da haber gidiyor ===");
        {
            // Rakip cikinca digerinin dugmesi hala canli duruyor; basildiginda hicbir yere
            // gitmeyecegi icin ona da haber vermek gerekiyor.
            var service = NewService();
            service.Open(NewMatch(a, b));

            var toNotify = service.Cancel(a.UserId);
            check("kimse istemese de rakip bildirilir", toNotify?.Opponent.Email == "b",
                toNotify?.Opponent.Email ?? "-");
        }

        Console.WriteLine();
        Console.WriteLine("=== Eslesmesi olmayan oyuncu rematch isteyemez ===");
        {
            var service = NewService();
            var stranger = new MatchPlayer(Guid.NewGuid(), "c", "conn-c");

            var result = service.Request(stranger.UserId, "conn-c");
            check("bilinmeyen oyuncu unavailable", result.State == RematchState.Unavailable,
                result.State.ToString());
            check("bilinmeyen oyuncunun iptali bos doner", service.Cancel(stranger.UserId) is null, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Yeni baglanti kimligi istekle birlikte guncellenir ===");
        {
            // Mac bittikten sonra istemci yeniden baglanmis olabilir; eski soket kimligine
            // gonderilen MatchFound hicbir yere ulasmazdi.
            var service = NewService();
            service.Open(NewMatch(a, b));

            service.Request(a.UserId, "conn-a-yeni");
            var ready = service.Request(b.UserId, "conn-b-yeni");

            check("A'nin yeni baglantisi kullanildi", ready.PlayerA?.ConnectionId == "conn-a-yeni",
                ready.PlayerA?.ConnectionId ?? "-");
            check("B'nin yeni baglantisi kullanildi", ready.PlayerB?.ConnectionId == "conn-b-yeni",
                ready.PlayerB?.ConnectionId ?? "-");

            // Baglanti kimligi guncellenirken oyuncunun adi kaybolmamali: rematch macinda
            // rakip adi bos gorunurdu.
            check("isimler korundu",
                ready.PlayerA?.DisplayName == "Oyuncu A" && ready.PlayerB?.DisplayName == "Oyuncu B",
                (ready.PlayerA?.DisplayName ?? "-") + " / " + (ready.PlayerB?.DisplayName ?? "-"));
        }

        Console.WriteLine();
        Console.WriteLine("=== Rematch maci normal mac gibi kurulur ===");
        {
            var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);

            var match = mm.CreateMatch(a, b);
            check("mac olustu", match is not null, "");
            check("iki oyuncu da macta",
                mm.FindMatchFor(a.UserId) == match && mm.FindMatchFor(b.UserId) == match, "");
            check("yeni deste dagitildi",
                match.State.HandA.Count == 3 && match.State.HandB.Count == 3, "");
            check("sira yazi-turaya uyuyor", match.State.ATurn == match.PlayerAStarts, "");
            check("aktif maclarda tek kayit", mm.ActiveMatches().Count == 1,
                "adet=" + mm.ActiveMatches().Count);

            // Yazi-tura gercekten donuyor mu: ayni ikili icin iki taraf da baslayabilmeli.
            var starters = new HashSet<bool>();
            for (int i = 0; i < 200; i++)
            {
                var fresh = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
                starters.Add(fresh.CreateMatch(a, b).PlayerAStarts);
            }
            check("yeni seride ilk hamle rastgele", starters.Count == 2,
                "gorulen deger sayisi: " + starters.Count);
        }
    }
}
