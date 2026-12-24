using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Game;
using TripleBackend.Hubs;
using TripleBackend.Services;

/// <summary>
/// Covers how a match ends: played out, and abandoned. The abandoned case runs the real
/// <see cref="MatchFlowService"/> against a hub that only records what was sent, because
/// the point being checked is exactly which side is told it lost.
/// </summary>
public static class OutcomeTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Oynanip biten mac: puanlar karar verir ===");
        {
            check("onde olan kazanir", MatchOutcome.FromPoints(70, 50) == MatchOutcome.Win,
                MatchOutcome.FromPoints(70, 50));
            check("geride olan kaybeder", MatchOutcome.FromPoints(50, 70) == MatchOutcome.Loss,
                MatchOutcome.FromPoints(50, 70));
            check("esitlik beraberlik", MatchOutcome.FromPoints(60, 60) == MatchOutcome.Draw,
                MatchOutcome.FromPoints(60, 60));
        }

        Console.WriteLine();
        Console.WriteLine("=== Kacan kaybeder, puan ne olursa olsun ===");
        {
            check("ayrilan kaybeder", MatchOutcome.ForForfeit(youLeft: true) == MatchOutcome.Loss,
                MatchOutcome.ForForfeit(true));
            check("kalan kazanir", MatchOutcome.ForForfeit(youLeft: false) == MatchOutcome.Win,
                MatchOutcome.ForForfeit(false));
            check("sebep tel uzerinde forfeit", MatchOutcome.Wire(MatchEndReason.Forfeit) == "forfeit",
                MatchOutcome.Wire(MatchEndReason.Forfeit));
            check("normal bitis completed", MatchOutcome.Wire(MatchEndReason.Completed) == "completed",
                MatchOutcome.Wire(MatchEndReason.Completed));
        }

        Console.WriteLine();
        Console.WriteLine("=== Baglanti kopunca sonuc iki tarafa da gider ===");
        {
            var hub = new RecordingHubContext();
            var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
            var flow = new MatchFlowService(hub, mm, new RematchService(NullLogger<RematchService>.Instance),
                NullLogger<MatchFlowService>.Instance);

            var a = new MatchPlayer(Guid.NewGuid(), "a", "conn-a");
            var b = new MatchPlayer(Guid.NewGuid(), "b", "conn-b");
            mm.Join(a);
            var match = mm.Join(b).Match!;

            // A ayrildi.
            flow.ForfeitAsync(match, a.UserId).GetAwaiter().GetResult();

            check("iki sonuc gonderildi", hub.Sent.Count == 2, "adet=" + hub.Sent.Count);

            var toA = hub.Sent.FirstOrDefault(s => s.ConnectionId == "conn-a").End;
            var toB = hub.Sent.FirstOrDefault(s => s.ConnectionId == "conn-b").End;

            check("ayrilan taraf kaybetti", toA is not null && toA.Result == MatchOutcome.Loss,
                toA?.Result ?? "-");
            check("kalan taraf kazandi", toB is not null && toB.Result == MatchOutcome.Win,
                toB?.Result ?? "-");
            check("sebep forfeit olarak gitti", toB is not null && toB.Reason == "forfeit",
                toB?.Reason ?? "-");
            check("mac aktif listeden dustu", mm.ActiveMatches().Count == 0,
                "adet=" + mm.ActiveMatches().Count);
            check("sayac durduruldu", match.MoveDeadline == DateTimeOffset.MaxValue,
                "deger=" + match.MoveDeadline);

            // Ikinci cagri hicbir sey gondermez: kopma ile son hamle ayni ana denk gelirse
            // bir istemciye once kazandin sonra kaybettin denmesi gerekirdi.
            flow.ForfeitAsync(match, b.UserId).GetAwaiter().GetResult();
            check("ikinci kez sonuc gonderilmez", hub.Sent.Count == 2, "adet=" + hub.Sent.Count);
        }

        Console.WriteLine();
        Console.WriteLine("=== Oynanip biten macta sebep completed ===");
        {
            var hub = new RecordingHubContext();
            var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
            var flow = new MatchFlowService(hub, mm, new RematchService(NullLogger<RematchService>.Instance),
                NullLogger<MatchFlowService>.Instance);

            var a = new MatchPlayer(Guid.NewGuid(), "a", "conn-a");
            var b = new MatchPlayer(Guid.NewGuid(), "b", "conn-b");
            mm.Join(a);
            var match = mm.Join(b).Match!;

            // Elleri bosaltana kadar oynatiyoruz: sirasi kimdeyse elinden rastgele bir kart.
            while (!match.State.IsFinished)
            {
                bool onTurn = match.State.ATurn;
                var card = match.State.PickRandomFromHand(onTurn);
                var player = match.PlayerFor(onTurn);
                var error = flow.PlayAsync(match, player.UserId, card).GetAwaiter().GetResult();

                if (error != MoveError.None)
                {
                    check("mac sonuna kadar oynanabildi", false, "hata=" + error);
                    break;
                }
            }

            var ends = hub.Sent.Select(s => s.End).ToList();
            check("iki sonuc gonderildi", ends.Count == 2, "adet=" + ends.Count);
            check("sebep completed", ends.All(e => e.Reason == "completed"),
                string.Join(",", ends.Select(e => e.Reason)));

            // Kart puanlari sabit oldugu icin iki tarafin toplami her macta ayni.
            check("puanlar tutarli",
                ends.Count == 2 && ends[0].YourPoints == ends[1].OpponentPoints
                                && ends[1].YourPoints == ends[0].OpponentPoints,
                ends.Count == 2 ? ends[0].YourPoints + "-" + ends[1].YourPoints : "-");

            // Biri kazandiysa oteki kaybetmis olmali; beraberlikte ikisi de beraberlik.
            bool consistent = ends.Count == 2 &&
                (ends[0].Result == MatchOutcome.Draw
                    ? ends[1].Result == MatchOutcome.Draw
                    : ends[0].Result != ends[1].Result);
            check("sonuclar birbirinin zitti", consistent,
                ends.Count == 2 ? ends[0].Result + " / " + ends[1].Result : "-");

            // Bitmis mac bir daha sonuc uretmez.
            int before = hub.Sent.Count;
            flow.ForfeitAsync(match, a.UserId).GetAwaiter().GetResult();
            check("bitmis macta kacis sonuc uretmez", hub.Sent.Count == before,
                "adet=" + hub.Sent.Count);
        }
    }

    //Kaydeden hub RecordingHub.cs'te: seri testleri de ayni mesaji okuyor.
}
