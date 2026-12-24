using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;
using TripleBackend.Services;

/// <summary>
/// Where two players stand with each other, which is the question the profile screen asks on
/// every draw. It used to answer it from memory -- it had sent a request, so it kept saying
/// "(asked)" -- and a request answered on the other player's phone never reached the row. These
/// tests pin the answer to the friendship row instead, in both directions and after both
/// answers.
///
/// A database, for the same reason the refresh token tests need one: the whole answer is a row.
/// </summary>
public static class FriendshipTests
{
    private sealed class Harness : IDisposable
    {
        private readonly SqliteConnection _connection;

        public AppDbContext Db { get; }
        public FriendshipService Service { get; }

        /// <summary>Two accounts, so a relationship has two sides to be read from.</summary>
        public User A { get; }
        public User B { get; }

        public Harness()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options);
            Db.Database.EnsureCreated();

            A = NewUser("a");
            B = NewUser("b");
            Db.Users.AddRange(A, B);
            Db.SaveChanges();

            Service = new FriendshipService(Db, new OnlineTracker());
        }

        private static User NewUser(string name) => new()
        {
            Id = Guid.NewGuid(),
            GoogleSubject = "test|" + name,
            Email = name + "@example.com",
            DisplayName = name,
            Username = name,
            UsernameNormalized = name
        };

        /// <summary>A third account, for the tests that need somebody who is not the pair.</summary>
        public User Add(string name)
        {
            var user = NewUser(name);
            Db.Users.Add(user);
            Db.SaveChanges();
            return user;
        }

        public FriendRelationDto Relation(User self, User other) =>
            Service.RelationAsync(self.Id, other.Id, default).GetAwaiter().GetResult();

        public Guid[] FriendIds(User self) =>
            Service.AcceptedFriendIdsAsync(self.Id, default).GetAwaiter().GetResult();

        /// <summary>Asks and accepts in one go, because most of these start from a friendship.</summary>
        public void Befriend(User a, User b)
        {
            Service.RequestAsync(a.Id, b.Id, default).GetAwaiter().GetResult();
            var row = Service.RelationAsync(a.Id, b.Id, default).GetAwaiter().GetResult();
            Service.AcceptAsync(b.Id, row.FriendshipId!.Value, default).GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            Db.Dispose();
            _connection.Dispose();
        }
    }

    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Arkadaslik durumu: satirdan okunuyor ===");
        {
            using var h = new Harness();

            check("baslangicta iliski yok", h.Relation(h.A, h.B).State == "none",
                h.Relation(h.A, h.B).State);
            check("kendisiyle iliskisi 'self'", h.Relation(h.A, h.A).State == "self",
                h.Relation(h.A, h.A).State);

            h.Service.RequestAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();

            var asker = h.Relation(h.A, h.B);
            var asked = h.Relation(h.B, h.A);

            // The same row, read from both ends: the direction is what the two screens differ by.
            check("isteyen taraf 'outgoing' gorur", asker.State == "outgoing", asker.State);
            check("istenen taraf 'incoming' gorur", asked.State == "incoming", asked.State);
            check("iki taraf ayni satiri gosterir",
                asker.FriendshipId is not null && asker.FriendshipId == asked.FriendshipId,
                asker.FriendshipId + " / " + asked.FriendshipId);
        }

        Console.WriteLine();
        Console.WriteLine("=== Kabul edildikten sonra iki taraf da 'friends' ===");
        {
            using var h = new Harness();

            h.Service.RequestAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();
            var pending = h.Relation(h.A, h.B);

            h.Service.AcceptAsync(h.B.Id, pending.FriendshipId!.Value, default).GetAwaiter().GetResult();

            // The bug this covers: A asked, B accepted on their own device, and A's screen was
            // never told anything but "you asked".
            check("isteyen taraf artik arkadas", h.Relation(h.A, h.B).State == "friends",
                h.Relation(h.A, h.B).State);
            check("kabul eden taraf da arkadas", h.Relation(h.B, h.A).State == "friends",
                h.Relation(h.B, h.A).State);
            check("satir kimligi ayni kaliyor",
                h.Relation(h.A, h.B).FriendshipId == pending.FriendshipId, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Silinince ve engellenince ===");
        {
            using var h = new Harness();

            h.Service.RequestAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();
            var row = h.Relation(h.A, h.B);

            // Declining is the same delete as unfriending, and it takes the state with it.
            h.Service.RemoveAsync(h.B.Id, row.FriendshipId!.Value, default).GetAwaiter().GetResult();

            check("reddedilen istek geriye iz birakmaz", h.Relation(h.A, h.B).State == "none",
                h.Relation(h.A, h.B).State);
            check("silinen satirin kimligi verilmez", h.Relation(h.A, h.B).FriendshipId is null, "");
        }

        {
            using var h = new Harness();

            h.Db.Friendships.Add(new Friendship
            {
                Id = Guid.CreateVersion7(),
                RequesterId = h.A.Id,
                AddresseeId = h.B.Id,
                Status = FriendshipStatus.Blocked,
                CreatedAt = DateTimeOffset.UtcNow,
                RespondedAt = DateTimeOffset.UtcNow
            });
            h.Db.SaveChanges();

            var blocked = h.Relation(h.A, h.B);

            check("engellenen taraf 'blocked' gorur", blocked.State == "blocked", blocked.State);

            // Either side may delete a friendship row, so naming the blocked row would hand the
            // blocked player a way to clear the block and ask again.
            check("engel satirinin kimligi verilmez", blocked.FriendshipId is null, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Varlik yayininin dinleyicileri: yalniz kabul edilmis arkadaslar ===");
        {
            using var h = new Harness();
            var c = h.Add("c");
            var d = h.Add("d");

            // B is a friend, C was only asked, D is a stranger. Only B should be told when A
            // opens or closes the game: telling C would say "the person you have not answered
            // yet just picked up their phone", and D has no business knowing at all.
            h.Befriend(h.A, h.B);
            h.Service.RequestAsync(h.A.Id, c.Id, default).GetAwaiter().GetResult();

            var audience = h.FriendIds(h.A);

            check("kabul edilmis arkadas listede", audience.Contains(h.B.Id), Show(audience));
            check("cevaplanmamis istek listede degil", !audience.Contains(c.Id), Show(audience));
            check("yabanci listede degil", !audience.Contains(d.Id), Show(audience));
            check("baska kimse yok", audience.Length == 1, Show(audience));

            // The row is one row whichever way it was asked, so the side that accepted has to
            // find the asker the same way -- otherwise half of every friendship goes untold.
            var fromTheOtherEnd = h.FriendIds(h.B);

            check("iliski iki yonlu okunuyor",
                fromTheOtherEnd.Length == 1 && fromTheOtherEnd[0] == h.A.Id, Show(fromTheOtherEnd));

            // Unfriending has to empty the audience too, or a removed friend keeps hearing.
            var removed = h.Relation(h.A, h.B);
            h.Service.RemoveAsync(h.A.Id, removed.FriendshipId!.Value, default).GetAwaiter().GetResult();

            check("silinen arkadas artik dinlemiyor", h.FriendIds(h.A).Length == 0,
                Show(h.FriendIds(h.A)));
        }
    }

    /// <summary>
    /// A block and a friendship never stand at once. Reported from a device: the in-match menu
    /// went on offering "add friend" to someone the player had blocked, and the server would
    /// have carried the request -- the Blocks table and this service had never been introduced.
    /// </summary>
    public static void RunBlocks(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Engel arkadasligi iki yonde de kapatiyor ===");
        {
            using var h = new Harness();
            var blocks = new BlockService(h.Db, Microsoft.Extensions.Logging.Abstractions.NullLogger<BlockService>.Instance);

            blocks.BlockAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();

            var mine = h.Service.RequestAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();
            check("engelleyen istek gonderemez", mine == FriendRequestOutcome.Blocked, mine.ToString());

            // The blocked side is answered apart, so the callers can tell them "sent" and tell
            // the blocker nothing. The row is what matters: none may be written.
            var theirs = h.Service.RequestAsync(h.B.Id, h.A.Id, default).GetAwaiter().GetResult();
            check("engellenen istek gonderemez", theirs == FriendRequestOutcome.BlockedByThem, theirs.ToString());
            check("hicbir satir yazilmadi", h.Relation(h.A, h.B).State == "none", h.Relation(h.A, h.B).State);
        }

        {
            using var h = new Harness();
            var blocks = new BlockService(h.Db, Microsoft.Extensions.Logging.Abstractions.NullLogger<BlockService>.Instance);

            // B asked first, then A blocked B. The waiting request must go, or A's list keeps
            // offering to accept the person A has just refused.
            h.Service.RequestAsync(h.B.Id, h.A.Id, default).GetAwaiter().GetResult();
            var waiting = h.Relation(h.A, h.B);

            blocks.BlockAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();

            check("bekleyen istek engelle siliniyor", h.Relation(h.A, h.B).State == "none",
                h.Relation(h.A, h.B).State);

            // And a screen drawn before the block cannot accept it afterwards. The row is put
            // back by hand to stand for one that outlived the block; the delete ran outside the
            // change tracker, so the tracker is cleared first or it still holds the old copy.
            h.Db.ChangeTracker.Clear();
            h.Db.Friendships.Add(new Friendship
            {
                Id = waiting.FriendshipId!.Value,
                RequesterId = h.B.Id,
                AddresseeId = h.A.Id,
                Status = FriendshipStatus.Pending,
                CreatedAt = DateTimeOffset.UtcNow
            });
            h.Db.SaveChanges();
            h.Db.ChangeTracker.Clear();

            var accepted = h.Service.AcceptAsync(h.A.Id, waiting.FriendshipId!.Value, default).GetAwaiter().GetResult();
            check("engelliyken kabul edilemez", accepted is null, accepted?.ToString() ?? "null");
            check("hala arkadas degiller", h.Relation(h.A, h.B).State != "friends", h.Relation(h.A, h.B).State);
        }

        {
            using var h = new Harness();
            var blocks = new BlockService(h.Db, Microsoft.Extensions.Logging.Abstractions.NullLogger<BlockService>.Instance);

            blocks.BlockAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();
            blocks.UnblockAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();

            // Lifting it gives the ordinary rules back, nothing left over.
            var after = h.Service.RequestAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();
            check("engel kalkinca istek gidiyor", after == FriendRequestOutcome.Sent, after.ToString());
        }
    }

    private static string Show(Guid[] ids) => ids.Length + " kisi";
}
