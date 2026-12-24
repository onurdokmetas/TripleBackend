using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Game;
using TripleBackend.Services;

/// <summary>
/// Ten seconds a move, fifteen for the first card of a hand; and a player who goes away is
/// played for by the clock and loses the match only after thirty seconds at once or sixty in all.
/// </summary>
public static class AwayTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 27, 12, 0, 0, TimeSpan.Zero);

    private static Match NewMatch(string ca = "ca", string cb = "cb")
    {
        var a = new MatchPlayer(Guid.NewGuid(), "a", ca);
        var b = new MatchPlayer(Guid.NewGuid(), "b", cb);

        return new Match
        {
            Id = Guid.NewGuid(),
            PlayerA = a,
            PlayerB = b,
            CreatedAt = T0,
            PlayerAStarts = true,
            State = new GameState(aStarts: true),
            Series = Series.Open(a.UserId, b.UserId)
        };
    }

    /// <summary>Plays one whole trick for whoever is on turn, twice.</summary>
    private static void PlayTrick(Match match)
    {
        for (int i = 0; i < 2; i++)
        {
            bool isA = match.State.ATurn;
            match.State.Play(isA, match.State.PickRandomFromHand(isA));
        }
    }

    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Hamle suresi: ilk el 15, sonrasi 10 ===");
        {
            var match = NewMatch();
            check("ilk elin ilk karti 15 saniye", MoveClock.SecondsFor(match) == 15, "");

            bool leader = match.State.ATurn;
            match.State.Play(leader, match.State.PickRandomFromHand(leader));
            check("ilk elin ikinci karti da 15 saniye", MoveClock.SecondsFor(match) == 15, "");

            bool answerer = match.State.ATurn;
            match.State.Play(answerer, match.State.PickRandomFromHand(answerer));
            check("ikinci elden itibaren 10 saniye", MoveClock.SecondsFor(match) == 10,
                "el=" + match.State.TricksPlayed);

            MoveClock.BeginTurn(match, finished: false, T0);
            check("tavan 10+12", match.MoveDeadline == T0.AddSeconds(22), "deger=" + match.MoveDeadline);

            bool onTurn = match.State.ATurn;
            MoveClock.TryStart(match, onTurn, match.MoveSequence, T0.AddSeconds(2));
            check("hazir raporundan sonra tam 10 saniye", match.MoveDeadline == T0.AddSeconds(12),
                "deger=" + match.MoveDeadline);
        }

        Console.WriteLine();
        Console.WriteLine("=== Yeni mac baslamadan zaman asimi olmaz ===");
        {
            var hub = new RecordingHubContext();
            var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
            var flow = new MatchFlowService(hub, mm, new RematchService(NullLogger<RematchService>.Instance),
                NullLogger<MatchFlowService>.Instance);

            mm.Join(new MatchPlayer(Guid.NewGuid(), "a", "ca"));
            var match = mm.Join(new MatchPlayer(Guid.NewGuid(), "b", "cb")).Match!;

            check("yeni macin sure siniri yok", match.MoveDeadline == DateTimeOffset.MaxValue, "deger=" + match.MoveDeadline);

            // Supurme, mac baslatilmadan once denk gelirse.
            flow.ApplyTimeoutAsync(match).GetAwaiter().GetResult();
            check("baslamadan kart atilmadi", match.State.HandA.Count == 3 && match.State.HandB.Count == 3
                && match.State.LeadCard is null, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Uzaktaki oyuncunun sayaci beklemeden baslar ===");
        {
            var match = NewMatch();
            PlayTrick(match);
            bool onTurn = match.State.ATurn;

            MoveClock.BeginTurn(match, finished: false, T0);
            check("sira ondayken acilista sayac durur", !match.ClockStarted, "");

            Absence.MarkAway(match, onTurn, T0.AddSeconds(3));
            check("uzaklasinca sayac hemen basladi", match.ClockStarted, "");
            check("ve tam 10 saniye", match.MoveDeadline == T0.AddSeconds(13), "deger=" + match.MoveDeadline);

            // Siradaki tur da onun olursa rapor beklenmez.
            var next = NewMatch();
            PlayTrick(next);
            Absence.MarkAway(next, next.State.ATurn, T0);
            MoveClock.BeginTurn(next, finished: false, T0.AddSeconds(1));
            check("uzaktaysa yeni turda sayac hemen calisir", next.ClockStarted
                && next.MoveDeadline == T0.AddSeconds(11), "deger=" + next.MoveDeadline);

            // Rakibin sirasi: uzaklasmak onun sayacina dokunmaz.
            var other = NewMatch();
            PlayTrick(other);
            MoveClock.BeginTurn(other, finished: false, T0);
            Absence.MarkAway(other, !other.State.ATurn, T0.AddSeconds(1));
            check("rakibin sayaci rapor bekler", !other.ClockStarted, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Uzakta kalma siniri: tek sefer 30, toplam 60 ===");
        {
            var match = NewMatch();

            check("ilk bildirim uzaklastirir", Absence.MarkAway(match, true, T0), "");
            check("ikinci bildirim ayni uzaklik sayilir", !Absence.MarkAway(match, true, T0.AddSeconds(5)), "");
            check("29 saniyede sure dolmadi", !Absence.Expired(match, true, T0.AddSeconds(29)), "");
            check("30 saniyede sure doldu", Absence.Expired(match, true, T0.AddSeconds(30)), "");
            check("uzakta olmayan icin dolmaz", !Absence.Expired(match, false, T0.AddSeconds(90)), "");

            var repeat = NewMatch();
            Absence.MarkAway(repeat, true, T0);
            Absence.MarkBack(repeat, true, T0.AddSeconds(25));
            Absence.MarkAway(repeat, true, T0.AddSeconds(40));
            Absence.MarkBack(repeat, true, T0.AddSeconds(65));
            check("iki kez 25 saniye: toplam 50", repeat.AwayTotalA == TimeSpan.FromSeconds(50),
                "toplam=" + repeat.AwayTotalA);

            Absence.MarkAway(repeat, true, T0.AddSeconds(80));
            check("ucuncu seferin 9. saniyesi toplam 59, dolmadi",
                !Absence.Expired(repeat, true, T0.AddSeconds(89)), "");
            check("10. saniyede toplam 60, doldu", Absence.Expired(repeat, true, T0.AddSeconds(90)), "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Kopup donen oyuncu yeni baglantiya baglanir, gec kalan cekilmis sayilir ===");
        {
            var hub = new RecordingHubContext();
            var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
            var flow = new MatchFlowService(hub, mm, new RematchService(NullLogger<RematchService>.Instance),
                NullLogger<MatchFlowService>.Instance);

            var a = new MatchPlayer(Guid.NewGuid(), "a", "conn-a");
            var b = new MatchPlayer(Guid.NewGuid(), "b", "conn-b");
            mm.Join(a);
            var match = mm.Join(b).Match!;

            var still = mm.HandleDisconnect(a.UserId, "conn-a");
            check("kopunca mac yikilmaz", still == match && mm.FindMatchFor(b.UserId) == match, "");

            flow.AwayAsync(match, a.UserId).GetAwaiter().GetResult();
            check("kopan uzakta", match.IsAway(match.IsPlayerA(a.UserId)), "");
            check("sonuc gonderilmedi", hub.Sent.Count == 0, "adet=" + hub.Sent.Count);

            bool resumed = flow.ResumeAsync(match, a.UserId, "conn-a2").GetAwaiter().GetResult();
            check("geri donus kabul edildi", resumed, "");
            check("yeni baglantiya baglandi",
                match.PlayerFor(match.IsPlayerA(a.UserId)).ConnectionId == "conn-a2", "");
            check("artik uzakta degil", !match.IsAway(match.IsPlayerA(a.UserId)), "");

            // Yine uzaklasir ve donmez.
            flow.AwayAsync(match, a.UserId).GetAwaiter().GetResult();
            flow.CheckAbsenceAsync(match, DateTimeOffset.UtcNow.AddSeconds(10)).GetAwaiter().GetResult();
            check("10 saniyede mac surer", hub.Sent.Count == 0, "adet=" + hub.Sent.Count);

            flow.CheckAbsenceAsync(match, DateTimeOffset.UtcNow.AddSeconds(31)).GetAwaiter().GetResult();
            check("31 saniyede cekilmis sayildi", hub.Sent.Count == 2, "adet=" + hub.Sent.Count);
            check("sonuc yeni baglantiya gitti", hub.LastTo("conn-a2")?.Result == MatchOutcome.Loss,
                "sonuc=" + hub.LastTo("conn-a2")?.Result);
            check("rakip kazandi", hub.LastTo("conn-b")?.Result == MatchOutcome.Win, "");
            check("mac listeden dustu", mm.FindMatchFor(b.UserId) is null, "");

            var kept = flow.RecentResultFor(a.UserId, match.Id.ToString());
            check("gec donen icin sonuc saklandi", kept?.Result == MatchOutcome.Loss && kept.Reason == "forfeit",
                "sonuc=" + kept?.Result + " sebep=" + kept?.Reason);
            check("baska macin sonucu verilmez", flow.RecentResultFor(a.UserId, Guid.NewGuid().ToString()) is null, "");
            check("biten maca donulmez",
                !flow.ResumeAsync(match, a.UserId, "conn-a3").GetAwaiter().GetResult(), "");
        }
    }
}
