using TripleBackend.Game;

public static class RulesTests
{
    /// <summary>
    /// Mirrors Unity's Main.Compare exactly as written, so the port can be checked
    /// against the original rather than against my reading of it.
    /// </summary>
    private static bool UnityCompare(Card first, Card second, Suit trump, bool firstIsPlayer)
    {
        int firstValue = (int)first.Rank;
        int secondValue = (int)second.Rank;

        if (first.Rank == Rank.Ace) firstValue += 14;
        else if (first.Rank == Rank.Two) firstValue += 12;
        else if (first.Rank == Rank.Three) firstValue += 13;

        if (second.Rank == Rank.Ace) secondValue += 14;
        else if (second.Rank == Rank.Two) secondValue += 12;
        else if (second.Rank == Rank.Three) secondValue += 13;

        if (first.Suit == trump && second.Suit != trump)
            return firstIsPlayer;

        if (first.Suit != trump && second.Suit == trump)
            return !firstIsPlayer;

        if (first.Suit == second.Suit)
            return firstIsPlayer ? firstValue > secondValue : secondValue > firstValue;

        return firstIsPlayer;
    }

    public static int Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Kart gucu sirasi ===");

        check("Three en guclu", GameRules.Strength(Rank.Three) == 16, "");
        check("Ace ikinci", GameRules.Strength(Rank.Ace) == 15, "");
        check("Two ucuncu", GameRules.Strength(Rank.Two) == 14, "");
        check("King dorduncu", GameRules.Strength(Rank.King) == 13, "");
        check("Three > Ace > Two > King",
            GameRules.Strength(Rank.Three) > GameRules.Strength(Rank.Ace)
            && GameRules.Strength(Rank.Ace) > GameRules.Strength(Rank.Two)
            && GameRules.Strength(Rank.Two) > GameRules.Strength(Rank.King), "");
        check("Four en zayif sayilardan",
            GameRules.Strength(Rank.Four) == 4 && GameRules.Strength(Rank.Ten) == 10, "");

        Console.WriteLine();
        Console.WriteLine("=== Puanlar ===");
        check("deste toplam 240 puan", GameRules.TotalPoints(GameRules.BuildDeck()) == 240,
            "toplam=" + GameRules.TotalPoints(GameRules.BuildDeck()));
        check("Three 30", GameRules.Points(Rank.Three) == 30, "");
        check("Ace 11", GameRules.Points(Rank.Ace) == 11, "");
        check("Two 10", GameRules.Points(Rank.Two) == 10, "");
        check("Dort-On arasi puansiz",
            GameRules.Points(Rank.Four) == 0 && GameRules.Points(Rank.Ten) == 0, "");

        Console.WriteLine();
        Console.WriteLine("=== El kazanma: Unity Compare ile birebir ayni mi ===");
        {
            var deck = GameRules.BuildDeck();
            int mismatches = 0;
            int cases = 0;
            string firstMismatch = "";

            foreach (Suit trump in Enum.GetValues<Suit>())
                foreach (var lead in deck)
                    foreach (var answer in deck)
                    {
                        if (lead == answer) continue;
                        cases++;

                        // firstIsPlayer=true iken Unity'nin donusu "lead kazandi" demek.
                        bool unityLeadWins = UnityCompare(lead, answer, trump, true);
                        bool ours = GameRules.LeadWins(lead, answer, trump);

                        if (unityLeadWins != ours)
                        {
                            mismatches++;
                            if (firstMismatch.Length == 0)
                                firstMismatch = "koz=" + trump + " " + lead + " vs " + answer
                                    + " unity=" + unityLeadWins + " bizim=" + ours;
                        }

                        // Ters yon: ikinci karti oynayan oyuncuysa sonuc tam tersi olmali.
                        bool unityAnswerWins = UnityCompare(lead, answer, trump, false);
                        if (unityAnswerWins == unityLeadWins)
                        {
                            mismatches++;
                            if (firstMismatch.Length == 0)
                                firstMismatch = "simetri bozuk: " + lead + " vs " + answer;
                        }
                    }

            check("tum kart ciftleri Unity ile ayni sonucu veriyor", mismatches == 0,
                cases + " kombinasyon" + (mismatches > 0 ? ", ilk fark: " + firstMismatch : ""));
        }

        Console.WriteLine();
        Console.WriteLine("=== El kazanma: elle secilmis ornekler ===");
        {
            var trump = Suit.Heart;

            check("koz kozsuzu yener",
                GameRules.LeadWins(new Card(Suit.Heart, Rank.Four), new Card(Suit.Spade, Rank.Three), trump), "");

            check("kozsuz lidere koz cevabi kazanir",
                !GameRules.LeadWins(new Card(Suit.Spade, Rank.Three), new Card(Suit.Heart, Rank.Four), trump), "");

            check("ayni renkte guclu olan kazanir",
                GameRules.LeadWins(new Card(Suit.Spade, Rank.Three), new Card(Suit.Spade, Rank.Ace), trump), "");

            check("ayni renkte Ace, King'i yener",
                GameRules.LeadWins(new Card(Suit.Spade, Rank.Ace), new Card(Suit.Spade, Rank.King), trump), "");

            check("renk tutmayan cevap kaybeder (yuksek olsa bile)",
                GameRules.LeadWins(new Card(Suit.Spade, Rank.Four), new Card(Suit.Club, Rank.Three), trump), "");

            check("iki koz arasinda guclu olan kazanir",
                !GameRules.LeadWins(new Card(Suit.Heart, Rank.King), new Card(Suit.Heart, Rank.Three), trump), "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Deste ve karistirma ===");
        {
            var deck = GameRules.BuildDeck();
            check("52 kart", deck.Count == 52, "adet=" + deck.Count);
            check("tekrar eden kart yok", deck.Distinct().Count() == 52, "");

            var a = GameRules.BuildDeck();
            var b = GameRules.BuildDeck();
            GameRules.Shuffle(a);
            GameRules.Shuffle(b);

            check("karistirma kart kaybetmiyor", a.Count == 52 && a.Distinct().Count() == 52, "");
            check("iki karistirma ayni cikmiyor", !a.SequenceEqual(b), "");
            check("karistirilmis deste hala 240 puan", GameRules.TotalPoints(a) == 240, "");

            // Her pozisyona farkli kartlar gelebiliyor mu (tek noktada sabitlenmis mi)
            var firstCards = new HashSet<Card>();
            for (int i = 0; i < 200; i++)
            {
                var d = GameRules.BuildDeck();
                GameRules.Shuffle(d);
                firstCards.Add(d[0]);
            }
            check("ilk pozisyon cesitleniyor", firstCards.Count > 20, "farkli ilk kart: " + firstCards.Count);
        }

        return 0;
    }
}
