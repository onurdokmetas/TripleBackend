using TripleBackend.Services;

/// <summary>
/// Invitations, and what happens to the ones nobody answered. The rule the hub leans on is
/// Clear: a player going into a match takes every invitation they were part of down with them,
/// in both directions. Only a dropped connection used to do that, which left a player who had
/// asked three friends and then queued with three friends still looking at an offer -- and
/// pressing it answered "busy", with nothing to clear it but ten minutes of waiting.
/// </summary>
public static class InviteTests
{
    private static MatchPlayer Player(Guid id, string name) => new(id, name + "@example.com", "conn-" + name, name);

    public static void Run(Action<string, bool, string> check)
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();

        Console.WriteLine();
        Console.WriteLine("=== Davet: bir maca giren her daveti goturur ===");
        {
            var invites = new InviteService();

            // A asks two friends, and is asked by a third: all three are about A.
            var toB = invites.Create(Player(a, "a"), b);
            var toC = invites.Create(Player(a, "a"), c);
            var fromD = invites.Create(Player(d, "d"), a);

            // And one that has nothing to do with A.
            var elsewhere = invites.Create(Player(b, "b"), c);

            var cleared = invites.Clear(a);

            check("A'nin gonderdigi iki davet de dondu",
                cleared.Any(i => i.Id == toB.Id) && cleared.Any(i => i.Id == toC.Id),
                cleared.Count + " davet");

            // Both directions: the sender of an invitation to A has to be told as well, or their
            // screen goes on saying "invited" to somebody who is now in a match.
            check("A'ya gelen davet de dondu", cleared.Any(i => i.Id == fromD.Id), "");
            check("ilgisiz davet dokunulmadi", !cleared.Any(i => i.Id == elsewhere.Id), "");

            check("temizlenen davet artik alinamiyor",
                invites.Take(toB.Id, b) is null && invites.Take(fromD.Id, a) is null, "");
            check("ilgisiz davet hala alinabiliyor", invites.Take(elsewhere.Id, c) is not null, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Davet: tek kullanimlik ===");
        {
            var invites = new InviteService();
            var invite = invites.Create(Player(a, "a"), b);

            check("cift dokunus ikinci kez alamiyor",
                invites.Take(invite.Id, b) is not null && invites.Take(invite.Id, b) is null, "");

            // Which is also why the accepted invitation is not among the ones the match start
            // cancels: it was taken before the match existed.
            var next = invites.Create(Player(a, "a"), b);
            invites.Take(next.Id, b);

            check("alinan davet temizlikte geri gelmiyor", invites.Clear(a).Count == 0, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Davet: kim alabilir ===");
        {
            var invites = new InviteService();
            var invite = invites.Create(Player(a, "a"), b);

            check("ucuncu bir oyuncu alamaz", invites.Take(invite.Id, c) is null, "");
            check("gonderen geri cekebilir", invites.Take(invite.Id, a) is not null, "");
        }
    }
}
