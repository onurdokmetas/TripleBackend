using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Services;

/// <summary>
/// The series: how many games a hand is worth, when a series is over, and who won it. Pure,
/// so it can be checked without a hub or a board — the same reason MatchOutcome is separate.
/// </summary>
public static class SeriesTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== El kac oyun degerinde ===");
        {
            check("120 puan kazandirmaz", MatchOutcome.GamesFor(120) == 0, "" + MatchOutcome.GamesFor(120));
            check("121 puan bir oyun", MatchOutcome.GamesFor(121) == 1, "" + MatchOutcome.GamesFor(121));
            check("160 puan hala bir oyun", MatchOutcome.GamesFor(160) == 1, "" + MatchOutcome.GamesFor(160));
            check("161 puan iki oyun", MatchOutcome.GamesFor(161) == 2, "" + MatchOutcome.GamesFor(161));
            check("210 puan hala iki oyun", MatchOutcome.GamesFor(210) == 2, "" + MatchOutcome.GamesFor(210));
            check("211 puan uc oyun", MatchOutcome.GamesFor(211) == 3, "" + MatchOutcome.GamesFor(211));
            check("240 puan uc oyun", MatchOutcome.GamesFor(240) == 3, "" + MatchOutcome.GamesFor(240));
            check("sifir puan kazandirmaz", MatchOutcome.GamesFor(0) == 0, "" + MatchOutcome.GamesFor(0));
        }

        Console.WriteLine();
        Console.WriteLine("=== Iki taraf birden oyun alamaz ===");
        {
            // Deste 240 puan; her mumkun bolunmede en fazla bir taraf 121'e ulasabilir.
            bool bothScored = false;
            int drawSplits = 0;

            for (int a = 0; a <= 240; a++)
            {
                int b = 240 - a;
                int ga = MatchOutcome.GamesFor(a);
                int gb = MatchOutcome.GamesFor(b);

                if (ga > 0 && gb > 0) bothScored = true;
                if (ga == 0 && gb == 0) drawSplits++;
            }

            check("hicbir bolunmede ikisi birden alamaz", !bothScored, "241 bolunme tarandi");
            check("yalnizca 120-120 iki tarafa da sifir verir", drawSplits == 1, "adet=" + drawSplits);
        }

        Console.WriteLine();
        Console.WriteLine("=== Seri birikiyor ve beste kapaniyor ===");
        {
            var a = Guid.NewGuid();
            var b = Guid.NewGuid();
            var series = Series.Open(a, b);

            check("acilista skor sifir", series.GamesA == 0 && series.GamesB == 0,
                series.GamesA + "-" + series.GamesB);
            check("acilista bitmemis", !series.IsOver, "besten uzak");

            series.AddHand(175, 65);   // A iki oyun
            check("iki oyun eklendi", series.GamesA == 2 && series.GamesB == 0,
                series.GamesA + "-" + series.GamesB);
            check("hala bitmemis", !series.IsOver, series.GamesA + "-" + series.GamesB);

            series.AddHand(120, 120);  // beraberlik
            check("beraberlik skoru degistirmiyor", series.GamesA == 2 && series.GamesB == 0,
                series.GamesA + "-" + series.GamesB);
            check("beraberlik el sayisina giriyor", series.HandsPlayed == 2, "el=" + series.HandsPlayed);

            series.AddHand(60, 180);   // B iki oyun
            check("iki taraf da ilerledi", series.GamesA == 2 && series.GamesB == 2,
                series.GamesA + "-" + series.GamesB);

            series.AddHand(215, 25);   // A uc oyun -> 5
            check("beste kapaniyor", series.IsOver, series.GamesA + "-" + series.GamesB);
            check("besi asabiliyor", series.GamesA == 5, "" + series.GamesA);

            // Ayni seri, bu sefer el sayilariyla. Oyun skoru 5-2, ama oynanan el dort: A iki
            // el kazandi (biri iki oyun, biri uc), B bir el, biri berabere. Profil ekrani bu
            // sayilari gosteriyor ve toplamlarinin tutmasi gerekiyor.
            check("A iki el kazandi", series.HandsWonA == 2, "" + series.HandsWonA);
            check("B bir el kazandi", series.HandsWonB == 1, "" + series.HandsWonB);
            check("dort el oynandi", series.HandsPlayed == 4, "" + series.HandsPlayed);
            check("el sayisi oyun skorundan farkli", series.HandsWonA != series.GamesA,
                "el=" + series.HandsWonA + " oyun=" + series.GamesA);
            check("kalan tek el berabere",
                series.HandsPlayed - series.HandsWonA - series.HandsWonB == 1,
                "" + (series.HandsPlayed - series.HandsWonA - series.HandsWonB));
        }

        Console.WriteLine();
        Console.WriteLine("=== Berabere el hicbir tarafa yazilmiyor ===");
        {
            var series = Series.Open(Guid.NewGuid(), Guid.NewGuid());

            series.AddHand(120, 120);
            series.AddHand(100, 140);

            check("berabere el kimseye yazilmadi", series.HandsWonA == 0, "" + series.HandsWonA);
            check("kazanilan el sahibini buldu", series.HandsWonB == 1, "" + series.HandsWonB);
            check("iki el de oynanmis sayiliyor", series.HandsPlayed == 2, "" + series.HandsPlayed);
        }

        Console.WriteLine();
        Console.WriteLine("=== Seriyi kim kazandi ===");
        {
            var a = Guid.NewGuid();
            var b = Guid.NewGuid();

            var aAhead = Series.Open(a, b);
            aAhead.AddHand(240, 0);
            aAhead.AddHand(240, 0);

            check("onde olan kazanir", aAhead.ResultForA(SeriesEndReason.Reached) == MatchOutcome.Win,
                aAhead.ResultForA(SeriesEndReason.Reached));
            check("Glicko skoru 1", aAhead.ScoreForA(SeriesEndReason.Reached) == 1.0,
                "" + aAhead.ScoreForA(SeriesEndReason.Reached));

            // Rematch yapilmadi, skor esit: kimse kazanmadi.
            var level = Series.Open(a, b);
            level.AddHand(130, 110);
            level.AddHand(110, 130);

            check("esitlik beraberlik", level.ResultForA(SeriesEndReason.Declined) == MatchOutcome.Draw,
                level.ResultForA(SeriesEndReason.Declined));
            check("beraberlikte Glicko skoru 0.5", level.ScoreForA(SeriesEndReason.Declined) == 0.5,
                "" + level.ScoreForA(SeriesEndReason.Declined));

            // Tek el oynanip birakildi: bir oyunla da olsa kazanan kazanmistir.
            var single = Series.Open(a, b);
            single.AddHand(125, 115);

            check("tek elle de kazanilir", single.ResultForA(SeriesEndReason.Declined) == MatchOutcome.Win,
                single.ResultForA(SeriesEndReason.Declined));
        }

        Console.WriteLine();
        Console.WriteLine("=== Kacan seriyi kaybeder, skor ne olursa olsun ===");
        {
            var a = Guid.NewGuid();
            var b = Guid.NewGuid();

            // A dort oyun onde ama birakiyor.
            var series = Series.Open(a, b);
            series.AddHand(240, 0);
            series.AddHand(240, 0);

            check("onde olan kacinca kaybeder",
                series.ResultForA(SeriesEndReason.Forfeit, a) == MatchOutcome.Loss,
                series.ResultForA(SeriesEndReason.Forfeit, a));
            check("kalan taraf kazanir",
                series.ResultForA(SeriesEndReason.Forfeit, b) == MatchOutcome.Win,
                series.ResultForA(SeriesEndReason.Forfeit, b));
            check("kacisin Glicko skoru sifir",
                series.ScoreForA(SeriesEndReason.Forfeit, a) == 0.0,
                "" + series.ScoreForA(SeriesEndReason.Forfeit, a));

            // Hic el oynanmadan kacmak da kaybettirir.
            var empty = Series.Open(a, b);
            check("el oynanmadan kacmak da kaybettirir",
                empty.ResultForA(SeriesEndReason.Forfeit, a) == MatchOutcome.Loss,
                empty.ResultForA(SeriesEndReason.Forfeit, a));
        }

        Console.WriteLine();
        Console.WriteLine("=== Seri kimlikleri ===");
        {
            var a = Guid.NewGuid();
            var b = Guid.NewGuid();
            var series = Series.Open(a, b);

            check("A dogru taninir", series.IsPlayerA(a), "");
            check("B A degil", !series.IsPlayerA(b), "");
            check("acilista kapali degil", !series.Closed, "");
            check("iki seri farkli kimlik alir", Series.Open(a, b).Id != Series.Open(a, b).Id, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Akis: el bitince seri skoru MatchEnded ile gidiyor ===");
        {
            var (hub, mm, flow) = NewFlow();
            var (pa, pb) = Players();
            mm.Join(pa);
            var match = mm.Join(pb).Match!;

            PlayOut(flow, match);

            var toA = hub.LastTo("conn-a");
            var toB = hub.LastTo("conn-b");

            check("iki tarafa da sonuc gitti", toA is not null && toB is not null, "");

            // Kimin kazandigi dagitima bagli; kontrol edilen sey oyun sayisinin puanla
            // tutarli olmasi ve iki tarafin birbirinin aynasini gormesi.
            check("oyun sayisi puanla tutarli",
                toA!.GamesYou == MatchOutcome.GamesFor(toA.YourPoints)
                && toA.GamesOpponent == MatchOutcome.GamesFor(toA.OpponentPoints),
                toA.YourPoints + " puan -> " + toA.GamesYou + " oyun");

            check("iki taraf ayni seriyi goruyor",
                toA.GamesYou == toB!.GamesOpponent && toA.GamesOpponent == toB.GamesYou,
                toA.GamesYou + "-" + toA.GamesOpponent + " / " + toB.GamesYou + "-" + toB.GamesOpponent);

            // Tek elde en fazla uc oyun kazanilir, yani seri bitemez.
            check("tek elden sonra seri surer", !toA.SeriesOver, "");
            check("seri surerken sonuc bildirilmez", toA.SeriesResult is null, toA.SeriesResult ?? "null");
            check("seri kapanmadi", !match.Series.Closed, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Akis: bese ulasan seri kapaniyor ===");
        {
            var (hub, mm, flow) = NewFlow();
            var (pa, pb) = Players();
            mm.Join(pa);
            var match = mm.Join(pb).Match!;

            // Seriyi kapanma esigine getiriyoruz; son el hangisi kazanirsa kazansin besi gecer.
            lock (match.Series.Gate)
            {
                match.Series.AddHand(240, 0);
                match.Series.AddHand(240, 0);
            }

            PlayOut(flow, match);

            var toA = hub.LastTo("conn-a");
            check("seri bitti olarak isaretlendi", toA!.SeriesOver, "");
            check("seri sonucu bildirildi", toA.SeriesResult is not null, toA.SeriesResult ?? "null");
            check("seri kapandi", match.Series.Closed, "");
            check("bese ulasildi", match.Series.IsOver,
                match.Series.GamesA + "-" + match.Series.GamesB);

            var toB = hub.LastTo("conn-b");
            check("seri sonuclari birbirinin zitti",
                toA.SeriesResult == MatchOutcome.Draw
                    ? toB!.SeriesResult == MatchOutcome.Draw
                    : toA.SeriesResult != toB!.SeriesResult,
                toA.SeriesResult + " / " + toB.SeriesResult);
        }

        Console.WriteLine();
        Console.WriteLine("=== Akis: kacis seriyi kapatir ===");
        {
            var (hub, mm, flow) = NewFlow();
            var (pa, pb) = Players();
            mm.Join(pa);
            var match = mm.Join(pb).Match!;

            // A dort oyun onde, yine de birakinca kaybediyor.
            lock (match.Series.Gate) match.Series.AddHand(240, 0);

            flow.ForfeitAsync(match, pa.UserId).GetAwaiter().GetResult();

            var toA = hub.LastTo("conn-a");
            var toB = hub.LastTo("conn-b");

            check("kacan seriyi kaybetti", toA!.SeriesResult == MatchOutcome.Loss,
                toA.SeriesResult ?? "null");
            check("kalan seriyi kazandi", toB!.SeriesResult == MatchOutcome.Win,
                toB.SeriesResult ?? "null");
            check("kacista seri bitmis sayilir", toA.SeriesOver, "");
            check("onde olmasi kurtarmadi", toA.GamesYou == 3 && toA.GamesOpponent == 0,
                toA.GamesYou + "-" + toA.GamesOpponent);
            check("seri kapandi", match.Series.Closed, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Akis: seri iki kez kapanmaz ===");
        {
            var (_, mm, flow) = NewFlow();
            var (pa, pb) = Players();
            mm.Join(pa);
            var match = mm.Join(pb).Match!;

            flow.CloseSeriesAsync(match.Series, SeriesEndReason.Declined).GetAwaiter().GetResult();
            check("ilk kapanis isliyor", match.Series.Closed, "");

            // Son elin cozulmesi ile soketin kopmasi ayni ana denk gelebilir; ikisi birden
            // kapatirsa seri iki kez derecelendirilirdi.
            flow.CloseSeriesAsync(match.Series, SeriesEndReason.Forfeit, pa.UserId)
                .GetAwaiter().GetResult();
            check("ikinci kapanis sessizce gecer", match.Series.Closed, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Akis: rematch ayni seriyi surduruyor ===");
        {
            var (_, mm, _) = NewFlow();
            var (pa, pb) = Players();
            mm.Join(pa);
            var first = mm.Join(pb).Match!;

            lock (first.Series.Gate) first.Series.AddHand(200, 40);

            // GameHub.RequestRematch bunu yapiyor: onceki seriyle yeni bir el kuruyor.
            var second = mm.CreateMatch(pa, pb, first.Series);

            check("yeni el ayni seriye ait", ReferenceEquals(second.Series, first.Series), "");
            check("skor tasindi", second.Series.GamesA == 2, "" + second.Series.GamesA);
            check("yeni el yeni kimlik aldi", second.Id != first.Id, "");

            // Kuyruktan gelen mac ise kendi serisini acar.
            var (pc, pd) = (new MatchPlayer(Guid.NewGuid(), "c", "conn-c"),
                            new MatchPlayer(Guid.NewGuid(), "d", "conn-d"));
            mm.Join(pc);
            var fresh = mm.Join(pd).Match!;
            check("kuyruktan gelen mac yeni seri acar", fresh.Series.GamesA == 0 && fresh.Series.GamesB == 0,
                fresh.Series.GamesA + "-" + fresh.Series.GamesB);
        }

        Console.WriteLine();
        Console.WriteLine("=== Seride ilk hamle sirayla degisiyor ===");
        {
            // Ilk el yazi-tura, sonraki her elde ilk hamle obur oyuncuya geciyor. Nasil
            // oynanir'in son sayfasi bunu soyluyor; 28 Eylul'e kadar her el yazi-turaydi.
            bool alwaysAlternates = true;
            bool firstVaries = false;
            bool? seenFirst = null;

            for (int round = 0; round < 100; round++)
            {
                var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
                var (pa, pb) = Players();
                var hand = mm.CreateMatch(pa, pb);

                bool aStartedFirst = hand.StartsFirst(pa.UserId);
                if (seenFirst is bool s && s != aStartedFirst) firstVaries = true;
                seenFirst = aStartedFirst;

                if (hand.Series.LastStarterUserId != (aStartedFirst ? pa.UserId : pb.UserId))
                    alwaysAlternates = false;

                bool aStarts = aStartedFirst;
                for (int next = 0; next < 4; next++)
                {
                    // Rematch oyunculari iki sirada da verebilir; kural kullaniciya bakmali.
                    hand = next % 2 == 0 ? mm.CreateMatch(pb, pa, hand.Series)
                                         : mm.CreateMatch(pa, pb, hand.Series);
                    bool now = hand.StartsFirst(pa.UserId);
                    if (now == aStarts) alwaysAlternates = false;
                    if (hand.State.ATurn != hand.PlayerAStarts) alwaysAlternates = false;
                    aStarts = now;
                }
            }

            check("her yeni elde ilk hamle obur oyuncuya gecer", alwaysAlternates, "100 seri x 4 el");
            check("serinin ilk eli hala rastgele", firstVaries, "100 seri");
        }
    }

    private static (RecordingHubContext Hub, MatchmakingService Mm, MatchFlowService Flow) NewFlow()
    {
        var hub = new RecordingHubContext();
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
        var flow = new MatchFlowService(hub, mm, new RematchService(NullLogger<RematchService>.Instance),
            NullLogger<MatchFlowService>.Instance);

        return (hub, mm, flow);
    }

    private static (MatchPlayer A, MatchPlayer B) Players() =>
        (new MatchPlayer(Guid.NewGuid(), "a", "conn-a"), new MatchPlayer(Guid.NewGuid(), "b", "conn-b"));

    /// <summary>Plays a hand to the end, whoever is on turn playing a random legal card.</summary>
    private static void PlayOut(MatchFlowService flow, Match match)
    {
        while (!match.State.IsFinished)
        {
            bool onTurn = match.State.ATurn;
            var card = match.State.PickRandomFromHand(onTurn);

            flow.PlayAsync(match, match.PlayerFor(onTurn).UserId, card).GetAwaiter().GetResult();
        }
    }
}
