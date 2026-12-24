using TripleBackend.Game;

public static class GameStateTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Baslangic dagitimi ===");
        {
            var g = new GameState(aStarts: true);

            check("A uc kart aldi", g.HandA.Count == 3, "adet=" + g.HandA.Count);
            check("B uc kart aldi", g.HandB.Count == 3, "adet=" + g.HandB.Count);
            check("eller ayri kartlar", !g.HandA.Intersect(g.HandB).Any(), "");
            check("koz karti elde degil",
                !g.HandA.Contains(g.TrumpCard) && !g.HandB.Contains(g.TrumpCard), "");
            check("koz rengi koz kartindan geliyor", g.Trump == g.TrumpCard.Suit, "");
            check("sira A'da", g.ATurn, "");
            check("oyun bitmemis", !g.IsFinished, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Hamle dogrulama ===");
        {
            var g = new GameState(aStarts: true);

            var bCard = g.HandB[0];
            var wrongTurn = g.Play(isA: false, bCard);
            check("sirasi olmayan oynayamaz",
                !wrongTurn.Accepted && wrongTurn.Error == MoveError.NotYourTurn, wrongTurn.Error.ToString());

            var notInHand = g.Play(isA: true, g.HandB[0]);
            check("elde olmayan kart oynanamaz",
                !notInHand.Accepted && notInHand.Error == MoveError.CardNotInHand, notInHand.Error.ToString());

            var aCard = g.HandA[0];
            var ok = g.Play(isA: true, aCard);
            check("gecerli hamle kabul edildi", ok.Accepted, "");
            check("kart elden dustu", !g.HandA.Contains(aCard) || g.HandA.Count == 2, "el=" + g.HandA.Count);
            check("sira B'ye gecti", !g.ATurn, "");
            check("el henuz tamamlanmadi", !ok.TrickCompleted, "");

            var second = g.Play(isA: false, g.HandB[0]);
            check("ikinci kart eli tamamladi", second.TrickCompleted, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== El kazanani sirayi alir ve kartlar cekilir ===");
        {
            var g = new GameState(aStarts: true);

            var lead = g.HandA[0];
            g.Play(true, lead);
            var answer = g.HandB[0];
            var result = g.Play(false, answer);

            bool expectedWinner = GameRules.LeadWins(lead, answer, g.Trump);
            check("kazanan kural motoruyla ayni", result.TrickWonByA == expectedWinner,
                "beklenen=" + expectedWinner + " gelen=" + result.TrickWonByA);
            check("kazanan siraya sahip", g.ATurn == result.TrickWonByA, "");
            check("iki taraf da tekrar uc karta dondu",
                g.HandA.Count == 3 && g.HandB.Count == 3, "A=" + g.HandA.Count + " B=" + g.HandB.Count);
        }

        Console.WriteLine();
        Console.WriteLine("=== El pozisyonlari: cekilen kart bosalan yuvaya gelir ===");
        {
            var g = new GameState(aStarts: true);

            check("acilista A'nin yuvalari 0,1,2",
                g.SlotOf(true, g.HandA[0]) == 0 && g.SlotOf(true, g.HandA[1]) == 1 && g.SlotOf(true, g.HandA[2]) == 2, "");
            check("acilista B'nin yuvalari 0,1,2",
                g.SlotOf(false, g.HandB[0]) == 0 && g.SlotOf(false, g.HandB[1]) == 1 && g.SlotOf(false, g.HandB[2]) == 2, "");
            check("elde olmayan kart -1 doner", g.SlotOf(true, g.HandB[0]) == -1, "");

            // Ortadaki karti oynayinca bosalan yuva 1 olmali.
            var lead = g.HandA[1];
            var leadResult = g.Play(true, lead);
            check("oynanan kartin yuvasi bildirildi", leadResult.LeadSlot == 1, "gelen=" + leadResult.LeadSlot);
            check("oynanan kart artik elde degil", g.SlotOf(true, lead) == -1, "");
            check("masadaki kartin yuvasi durumda duruyor", g.LeadSlot == 1, "gelen=" + g.LeadSlot);

            var aBeforeDraw = g.HandA.ToList();
            var bBeforeDraw = g.HandB.ToList();

            var answer = g.HandB[2];
            var trickResult = g.Play(false, answer);
            check("cevap kartinin yuvasi bildirildi", trickResult.AnswerSlot == 2, "gelen=" + trickResult.AnswerSlot);
            check("acilis yuvasi el bitiminde de dogru", trickResult.LeadSlot == 1, "gelen=" + trickResult.LeadSlot);
            check("masa bosalinca yuva -1", g.LeadSlot == -1, "gelen=" + g.LeadSlot);

            // Cekilen kartlar sona degil, bosalan yuvaya gitmeli.
            check("A yeniden uc dolu yuva", SlotsConsistent(g, true), Slots(g, true));
            check("B yeniden uc dolu yuva", SlotsConsistent(g, false), Slots(g, false));

            // Istemci de kendi tarafinda "ilk bos yuva"ya koyuyor. Iki taraf ayni yuvayi
            // doldurmazsa rakibin elinin aynasi bir yuva kayar ve o andan sonra bildirilen
            // her pozisyon yanlis karta denk gelir -- ekranda oynanmayan kart havalanir.
            var aDrew = g.HandA.Except(aBeforeDraw).Single();
            var bDrew = g.HandB.Except(bBeforeDraw).Single();

            check("A'nin cektigi kart bosalan 1. yuvaya geldi",
                g.SlotOf(true, aDrew) == 1, "gelen=" + g.SlotOf(true, aDrew));
            check("B'nin cektigi kart bosalan 2. yuvaya geldi",
                g.SlotOf(false, bDrew) == 2, "gelen=" + g.SlotOf(false, bDrew));
        }

        Console.WriteLine();
        Console.WriteLine("=== Zorunlu hamle: yalnizca son elde, iki yarisinda da ===");
        {
            var g = new GameState(aStarts: true);

            check("acilista hamle zorunlu degil", !g.MoveIsForced, "");

            // Elde tek kart kalmasi ancak deste bittikten sonra mumkun: o zamana kadar her el
            // sonunda iki taraf da ceker. Zorunlulugun ilk kez nerede dogdugu olculuyor.
            var forcedAt = new List<string>();
            int moves = 0;

            while (!g.IsFinished && moves < 100)
            {
                if (g.MoveIsForced)
                    forcedAt.Add("A=" + g.HandA.Count + " B=" + g.HandB.Count
                                 + " deste=" + g.CardsLeftInShoe + " el=" + g.TricksPlayed);

                bool isA = g.ATurn;
                var hand = g.HandOf(isA);
                if (hand.Count == 0) break;

                if (!g.Play(isA, hand[0]).Accepted) break;
                moves++;
            }

            check("oyun bitti", g.IsFinished, "hamle=" + moves);
            check("biten oyunda hamle zorunlu degil", !g.MoveIsForced, "");

            // Son el iki hamle: 1-1 iken acan, sonra 0-1 iken cevap veren. Ikisi de zorunlu,
            // baska hicbir an degil.
            check("zorunluluk tam iki kez dogdu", forcedAt.Count == 2,
                "adet=" + forcedAt.Count + " -> " + string.Join(" ; ", forcedAt));

            if (forcedAt.Count == 2)
            {
                check("ilki son elin acilisi (1-1, deste bos)",
                    forcedAt[0].Contains("A=1 B=1") && forcedAt[0].Contains("deste=0"), forcedAt[0]);
                check("ikincisi son elin cevabi (bir taraf bos)",
                    forcedAt[1].Contains("A=0 B=1") || forcedAt[1].Contains("A=1 B=0"), forcedAt[1]);
            }
        }

        Console.WriteLine();
        Console.WriteLine("=== Zorunlu hamle degisim mumkunse devreye girmez ===");
        {
            // Kural "elde tek kart" degil "yapacak tek sey" demek. Degisim acikken oyuncunun
            // hala bir karari var, o yuzden yerine oynanmamali. Gercek bir oyunda bu ikisi bir
            // araya gelmiyor -- deste bitmeden el ucten inmiyor -- ama kural buna dayanmasin.
            GameState swappable = null;
            for (int i = 0; i < 20000 && swappable is null; i++)
            {
                var candidate = new GameState(true);
                if (candidate.CanSwapTrumpSeven(true)) swappable = candidate;
            }

            check("degisim yapilabilen dagitim bulundu", swappable is not null, "");

            if (swappable is not null)
                check("degisim mumkunken uc kartla zorunluluk yok", !swappable.MoveIsForced,
                    "el=" + swappable.HandA.Count);
        }

        Console.WriteLine();
        Console.WriteLine("=== Tam oyun boyunca yuvalar tutarli kaliyor ===");
        {
            var g = new GameState(aStarts: true);
            bool consistent = true;
            int moves = 0;

            while (!g.IsFinished && moves < 100)
            {
                bool isA = g.ATurn;
                var hand = g.HandOf(isA);
                if (hand.Count == 0) break;

                var result = g.Play(isA, hand[0]);
                if (!result.Accepted) break;
                moves++;

                if (!SlotsConsistent(g, true) || !SlotsConsistent(g, false))
                {
                    consistent = false;
                    break;
                }
            }

            check("oyun bitti", g.IsFinished, "hamle=" + moves);
            check("her hamleden sonra yuvalar tutarli", consistent,
                consistent ? "" : "A=" + Slots(g, true) + " B=" + Slots(g, false));
        }

        Console.WriteLine();
        Console.WriteLine("=== Koz yedilisi degisimi ===");
        {
            // Kozu Three olan bir dagitim bulana kadar dene
            GameState found = null;
            for (int i = 0; i < 3000 && found is null; i++)
            {
                var candidate = new GameState(true);
                if (candidate.TrumpCard.Rank == Rank.Three) found = candidate;
            }

            check("Three kozlu dagitim bulundu", found is not null, "");

            if (found is not null)
            {
                var seven = new Card(found.Trump, Rank.Seven);
                bool aHasSeven = found.HandA.Contains(seven);
                bool bHasSeven = found.HandB.Contains(seven);

                // Yalnizca sirasi olan ve daha kart oynamamis oyuncu degisim yapabilir.
                // found her zaman A'nin sirasiyla basliyor.
                check("yedili sahibi degisim yapabilir",
                    found.CanSwapTrumpSeven(true) == aHasSeven && !found.CanSwapTrumpSeven(false), "");

                if (bHasSeven)
                    check("sirasi olmayan yedili sahibi degisim yapamaz", !found.CanSwapTrumpSeven(false), "");

                check("degisim olmadan yuva -1", found.TrumpSwapSlot == -1, "gelen=" + found.TrumpSwapSlot);
            }

            // Degisimin kendisini olusturan dagitim yukaridaki kadar sik cikmiyor: kozun Three
            // olmasi yetmiyor, yedilinin de sirasi olan tarafta olmasi gerekiyor. Asagidaki
            // kontroller rastgeleye birakilamaz, o yuzden ikisi birden saglanan bir dagitim
            // ayrica araniyor.
            {
                GameState swappable = null;
                for (int i = 0; i < 20000 && swappable is null; i++)
                {
                    var candidate = new GameState(true);
                    if (candidate.CanSwapTrumpSeven(true)) swappable = candidate;
                }

                check("degisim yapilabilen dagitim bulundu", swappable is not null, "");

                if (swappable is not null)
                {
                    var seven = new Card(swappable.Trump, Rank.Seven);
                    var oldTrumpCard = swappable.TrumpCard;
                    int sevenSlot = swappable.SlotOf(true, seven);

                    var swap = swappable.SwapTrumpSeven(true);
                    check("degisim kabul edildi", swap.Accepted, "");
                    check("yedili masaya cikti", swappable.TrumpCard == seven, "");
                    check("eski koz karti ele gecti", swappable.HandA.Contains(oldTrumpCard), "");
                    check("el boyutu degismedi", swappable.HandA.Count == 3, "el=" + swappable.HandA.Count);
                    check("koz rengi degismedi", swappable.Trump == seven.Suit, "");
                    check("degisimde yuvalar tutarli kaldi",
                        SlotsConsistent(swappable, true), Slots(swappable, true));

                    // Istemci kendi elini karta gore esliyor ama rakibin eli vekil kartlarla
                    // ciziliyor: hangi yuvada takas oldugunu yalnizca bu soyluyor. Yanlis yuva
                    // secilirse o elin iki aynasi mac boyunca bir yuva kayik kalir.
                    check("degisim yuvasi bildirildi",
                        swappable.TrumpSwapSlot == sevenSlot,
                        "gelen=" + swappable.TrumpSwapSlot + " beklenen=" + sevenSlot);
                    check("uclu yedilinin yuvasini aldi",
                        swappable.SlotOf(true, oldTrumpCard) == sevenSlot,
                        "gelen=" + swappable.SlotOf(true, oldTrumpCard));
                }
            }

            var noThree = new GameState(true);
            if (noThree.TrumpCard.Rank != Rank.Three)
                check("koz karti Three degilse degisim yok",
                    !noThree.CanSwapTrumpSeven(true) && !noThree.CanSwapTrumpSeven(false), "");

            // Masaya kart cikinca degisim kapanir: el basladiktan sonra izin verilmez.
            {
                GameState leading = null;
                for (int i = 0; i < 3000 && leading is null; i++)
                {
                    var candidate = new GameState(true);
                    if (candidate.TrumpCard.Rank == Rank.Three
                        && candidate.HandA.Contains(new Card(candidate.Trump, Rank.Seven)))
                        leading = candidate;
                }

                check("A'nin elinde koz yedilisi olan Three kozlu dagitim bulundu", leading is not null, "");

                if (leading is not null)
                {
                    check("kart oynanmadan degisim mumkun", leading.CanSwapTrumpSeven(true), "");

                    var other = leading.HandA.First(c => !c.Equals(new Card(leading.Trump, Rank.Seven)));
                    leading.Play(true, other);

                    check("kart oynandiktan sonra ayni oyuncu degisemez", !leading.CanSwapTrumpSeven(true), "");
                    check("masada kart varken cevap veren de degisemez", !leading.CanSwapTrumpSeven(false), "");
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine("=== Tam oyun: 26 el, 240 puan, kart kaybi yok ===");
        {
            int gamesChecked = 0;
            int failures = 0;
            string detail = "";

            for (int game = 0; game < 200; game++)
            {
                var g = new GameState(aStarts: game % 2 == 0);
                int guard = 0;

                while (!g.IsFinished && guard++ < 200)
                {
                    bool isA = g.ATurn;
                    var card = g.PickRandomFromHand(isA);
                    var r = g.Play(isA, card);
                    if (!r.Accepted) { failures++; detail = "hamle reddedildi: " + r.Error; break; }
                }

                if (!g.IsFinished) { failures++; detail = "oyun bitmedi, tur=" + guard; break; }

                var (a, b) = g.Points();
                if (a + b != 240) { failures++; detail = "puan toplami " + (a + b) + " (A=" + a + " B=" + b + ")"; break; }
                if (g.TricksPlayed != 26) { failures++; detail = "el sayisi " + g.TricksPlayed; break; }
                if (g.HandA.Count != 0 || g.HandB.Count != 0) { failures++; detail = "eller bosalmadi"; break; }

                gamesChecked++;
            }

            check("200 oyun sorunsuz tamamlandi", failures == 0, failures == 0 ? gamesChecked + " oyun" : detail);
        }

        Console.WriteLine();
        Console.WriteLine("=== Biten oyunda hamle kabul edilmez ===");
        {
            var g = new GameState(true);
            int guard = 0;
            while (!g.IsFinished && guard++ < 200)
                g.Play(g.ATurn, g.PickRandomFromHand(g.ATurn));

            var after = g.Play(true, new Card(Suit.Heart, Rank.Ace));
            check("bitmis oyunda hamle reddedilir",
                !after.Accepted && after.Error == MoveError.GameOver, after.Error.ToString());
        }
    }

    /// <summary>
    /// Every card in the hand sits in its own slot in 0..2. The client relies on this to
    /// animate the opponent's card out of the position it was actually played from.
    /// </summary>
    private static bool SlotsConsistent(GameState g, bool isA)
    {
        var hand = g.HandOf(isA);
        var used = new HashSet<int>();

        foreach (var card in hand)
        {
            int slot = g.SlotOf(isA, card);
            if (slot < 0 || slot > 2) return false;
            if (!used.Add(slot)) return false;
        }

        return used.Count == hand.Count;
    }

    private static string Slots(GameState g, bool isA)
    {
        var parts = new List<string>();
        foreach (var card in g.HandOf(isA)) parts.Add(g.SlotOf(isA, card).ToString());
        return "[" + string.Join(",", parts) + "]";
    }
}
