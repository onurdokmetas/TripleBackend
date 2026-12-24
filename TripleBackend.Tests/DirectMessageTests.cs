using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;
using TripleBackend.Services;

/// <summary>
/// Messages between friends (26 September). The rules are the user's: only between friends,
/// only while neither has chat off, the length and pace of match chat, the last hundred of a
/// conversation and nothing older than thirty days, and everything gone when the two stop being
/// friends.
/// </summary>
public static class DirectMessageTests
{
    private sealed class Harness : IDisposable
    {
        private readonly SqliteConnection _connection;

        public AppDbContext Db { get; }
        public ManualClock Clock { get; } = new();
        public DirectMessageService Messages { get; }
        public FriendshipService Friends { get; }
        public User A { get; }
        public User B { get; }

        public Harness()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
            Db.Database.EnsureCreated();

            A = NewUser("a");
            B = NewUser("b");
            Db.Users.AddRange(A, B);
            Db.SaveChanges();

            Messages = new DirectMessageService(Db, Clock);
            Friends = new FriendshipService(Db, new OnlineTracker());
        }

        public User Add(string name)
        {
            var user = NewUser(name);
            Db.Users.Add(user);
            Db.SaveChanges();
            return user;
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

        public void Befriend(User a, User b)
        {
            Friends.RequestAsync(a.Id, b.Id, default).GetAwaiter().GetResult();
            var row = Friends.RelationAsync(a.Id, b.Id, default).GetAwaiter().GetResult();
            Friends.AcceptAsync(b.Id, row.FriendshipId!.Value, default).GetAwaiter().GetResult();
        }

        public MessageSendResult Send(User from, User to, string text)
        {
            var result = Messages.SendAsync(from.Id, to.Id, text, default).GetAwaiter().GetResult();
            Clock.Advance(TimeSpan.FromSeconds(2));
            return result;
        }

        public ConversationDto? Read(User self, User other) =>
            Messages.ConversationAsync(self.Id, other.Id, default).GetAwaiter().GetResult();

        public void SetMode(User user, string mode)
        {
            Db.Users.Where(u => u.Id == user.Id).ExecuteUpdate(s => s.SetProperty(u => u.ChatMode, mode));
            Db.ChangeTracker.Clear();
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
        Console.WriteLine("=== Arkadas mesajlari ===");

        using (var h = new Harness())
        {
            check("arkadas degilken gonderilemez",
                h.Send(h.A, h.B, "selam").Outcome == MessageSendOutcome.NotFriends, "");
            check("arkadas degilken okunamaz", h.Read(h.A, h.B) is null, "");

            h.Befriend(h.A, h.B);

            var sent = h.Send(h.A, h.B, "selam");
            check("arkadasa gidiyor", sent.Outcome == MessageSendOutcome.Sent && sent.Message!.Mine, sent.Outcome.ToString());
            h.Send(h.B, h.A, "merhaba");

            var mine = h.Read(h.A, h.B)!;
            check("sira ve taraf dogru", mine.Messages.Length == 2
                && mine.Messages[0].Text == "selam" && mine.Messages[0].Mine
                && mine.Messages[1].Text == "merhaba" && !mine.Messages[1].Mine,
                string.Join(" | ", mine.Messages.Select(m => (m.Mine ? "ben:" : "o:") + m.Text)));

            var theirs = h.Read(h.B, h.A)!;
            check("karsi taraf ayni konusmayi goruyor", theirs.Messages.Length == 2
                && !theirs.Messages[0].Mine && theirs.Messages[1].Mine, "");

            int unread = h.Db.DirectMessages.Count(m => m.RecipientId == h.B.Id && m.ReadAt == null);
            check("acinca okundu isaretleniyor", unread == 0, "okunmamis=" + unread);
        }

        using (var h = new Harness())
        {
            h.Befriend(h.A, h.B);

            check("bos mesaj reddedilir", h.Send(h.A, h.B, "   ").Outcome == MessageSendOutcome.Empty, "");

            var longText = new string('x', 500);
            var result = h.Send(h.A, h.B, longText);
            check("mac sohbetiyle ayni uzunluk", result.Message!.Text.Length == ChatText.MaxLength,
                "uzunluk=" + result.Message.Text.Length);

            var flat = h.Send(h.A, h.B, "iki\nsatir");
            check("satir sonlari duzleniyor", flat.Message!.Text == "iki satir", flat.Message.Text);

            h.Messages.SendAsync(h.A.Id, h.B.Id, "bir", default).GetAwaiter().GetResult();
            var fast = h.Messages.SendAsync(h.A.Id, h.B.Id, "iki", default).GetAwaiter().GetResult();
            check("mac sohbetinin hizi", fast.Outcome == MessageSendOutcome.TooFast, fast.Outcome.ToString());
        }

        using (var h = new Harness())
        {
            h.Befriend(h.A, h.B);

            h.SetMode(h.B, ChatModes.Off);
            check("alicinin sohbeti kapaliysa gitmiyor",
                h.Send(h.A, h.B, "selam").Outcome == MessageSendOutcome.ChatOff, "");

            h.SetMode(h.B, ChatModes.FriendsOnly);
            check("sadece arkadaslarla ayarinda gidiyor",
                h.Send(h.A, h.B, "selam").Outcome == MessageSendOutcome.Sent, "");

            h.SetMode(h.A, ChatModes.Off);
            check("gonderenin sohbeti kapaliysa da gitmiyor",
                h.Send(h.A, h.B, "selam").Outcome == MessageSendOutcome.ChatOff, "");
        }

        using (var h = new Harness())
        {
            h.Befriend(h.A, h.B);

            for (int i = 0; i < DirectMessageService.KeepPerConversation + 5; i++)
                h.Send(i % 2 == 0 ? h.A : h.B, i % 2 == 0 ? h.B : h.A, "m" + i);

            int stored = h.Db.DirectMessages.Count();
            var read = h.Read(h.A, h.B)!;
            check("konusma basina son 100", stored == DirectMessageService.KeepPerConversation
                && read.Messages.Length == DirectMessageService.KeepPerConversation, "saklanan=" + stored);
            check("en eskiler gidiyor", read.Messages[0].Text == "m5" && read.Messages[^1].Text == "m104",
                read.Messages[0].Text + " .. " + read.Messages[^1].Text);
        }

        using (var h = new Harness())
        {
            h.Befriend(h.A, h.B);
            var c = h.Add("c");
            h.Befriend(h.A, c);

            h.Send(h.A, h.B, "eski");
            h.Clock.Advance(DirectMessageService.Retention + TimeSpan.FromMinutes(1));

            check("30 gunden eski okunmuyor", h.Read(h.A, h.B)!.Messages.Length == 0, "");

            h.Send(h.A, c, "yeni");
            int left = h.Db.DirectMessages.Count(m => m.Text == "eski");
            check("30 gunden eskiler yazarken siliniyor, baska konusmada bile", left == 0, "kalan=" + left);
        }

        using (var h = new Harness())
        {
            h.Befriend(h.A, h.B);
            var c = h.Add("c");
            h.Befriend(h.A, c);

            h.Send(h.A, h.B, "bu gidecek");
            h.Send(h.B, h.A, "bu da");
            h.Send(h.A, c, "bu kalacak");

            var friendship = h.Friends.RelationAsync(h.A.Id, h.B.Id, default).GetAwaiter().GetResult();
            h.Friends.RemoveAsync(h.B.Id, friendship.FriendshipId!.Value, default).GetAwaiter().GetResult();

            int pair = h.Db.DirectMessages.Count(m => (m.SenderId == h.A.Id && m.RecipientId == h.B.Id)
                                                   || (m.SenderId == h.B.Id && m.RecipientId == h.A.Id));
            int other = h.Db.DirectMessages.Count(m => m.RecipientId == c.Id);
            check("arkadasliktan cikinca konusma siliniyor", pair == 0, "kalan=" + pair);
            check("baska arkadasin konusmasi duruyor", other == 1, "kalan=" + other);
            check("artik gonderilemez", h.Send(h.A, h.B, "selam").Outcome == MessageSendOutcome.NotFriends, "");
        }

        using (var h = new Harness())
        {
            h.Befriend(h.A, h.B);
            var c = h.Add("c");
            h.Befriend(h.A, c);

            h.Send(h.B, h.A, "bir");
            h.Send(h.B, h.A, "iki");
            h.Send(c, h.A, "uc");

            var unread = h.Messages.UnreadAsync(h.A.Id, default).GetAwaiter().GetResult();
            check("okunmamislar kisi kisi", unread.Senders.Length == 2
                && unread.Senders[0].UserId == c.Id && unread.Senders[0].Count == 1
                && unread.Senders[1].UserId == h.B.Id && unread.Senders[1].Count == 2
                && unread.Senders[1].Username == "b",
                string.Join(", ", unread.Senders.Select(x => x.Username + "=" + x.Count)));

            var own = h.Messages.UnreadAsync(h.B.Id, default).GetAwaiter().GetResult();
            check("kendi yazdigi okunmamis sayilmiyor", own.Senders.Length == 0, "sayi=" + own.Senders.Length);

            h.Read(h.A, h.B);
            var after = h.Messages.UnreadAsync(h.A.Id, default).GetAwaiter().GetResult();
            check("konusmayi acinca o kisi dusuyor", after.Senders.Length == 1 && after.Senders[0].UserId == c.Id,
                string.Join(", ", after.Senders.Select(x => x.Username)));
        }

        check("ayar degerleri", ChatModes.IsValid("on") && ChatModes.IsValid("friends") && ChatModes.IsValid("off")
            && !ChatModes.IsValid("ON") && !ChatModes.IsValid(null), "");
    }
}
