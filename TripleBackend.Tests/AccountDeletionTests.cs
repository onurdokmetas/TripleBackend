using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;
using TripleBackend.Services;

/// <summary>
/// Deleting an account takes everything that belongs to it and leaves the series it played,
/// pointing at nobody, so the opponent's record still adds up.
/// </summary>
public static class AccountDeletionTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Hesap silme: her sey gider, maclar kalir ama kimseye bagli degil ===");

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();

        var users = new UserService(db);
        var now = DateTimeOffset.UtcNow;

        var a = users.SignInAsync(new ExternalIdentity(LoginProviders.Facebook, "f-a", "a@example.com", true, "A",
            Picture: new PictureData([1, 2, 3], "image/jpeg")), default).Result;
        var b = users.SignInAsync(new ExternalIdentity(LoginProviders.Google, "g-b", "b@example.com", true, "B"), default).Result;

        db.Friendships.Add(new Friendship { Id = Guid.NewGuid(), RequesterId = a.Id, AddresseeId = b.Id, Status = FriendshipStatus.Accepted, CreatedAt = now });
        db.DirectMessages.Add(new DirectMessage { Id = Guid.NewGuid(), SenderId = b.Id, RecipientId = a.Id, Text = "selam", CreatedAt = now.UtcDateTime });
        db.Blocks.Add(new Block { Id = Guid.NewGuid(), BlockerId = b.Id, BlockedId = a.Id, CreatedAt = now });
        db.Reports.Add(new Report { Id = Guid.NewGuid(), ReporterId = a.Id, ReportedId = b.Id, Source = "match", CreatedAt = now });
        db.RefreshTokens.Add(new RefreshToken { Id = Guid.NewGuid(), UserId = a.Id, TokenHash = "h", FamilyId = Guid.NewGuid(), CreatedAt = now, ExpiresAt = now.AddDays(1) });
        var series = new MatchSeries { Id = Guid.NewGuid(), PlayerAId = a.Id, PlayerBId = b.Id, LeaverId = a.Id, StartedAt = now, EndedAt = now, ResultForA = "loss", EndReason = "forfeit" };
        db.MatchSeries.Add(series);
        db.SaveChanges();

        bool deleted = users.DeleteAccountAsync(a.Id, default).Result;
        db.ChangeTracker.Clear();

        check("hesap silindi", deleted && !db.Users.Any(u => u.Id == a.Id), "");
        check("giris yollari ve resim gitti", !db.UserLogins.Any(l => l.UserId == a.Id) && !db.UserPictures.Any(), "");
        check("arkadaslik, mesaj, engel, sikayet gitti", !db.Friendships.Any() && !db.DirectMessages.Any()
            && !db.Blocks.Any() && !db.Reports.Any(), "");
        check("oturum anahtarlari gitti", !db.RefreshTokens.Any(t => t.UserId == a.Id), "");

        var kept = db.MatchSeries.Single(s => s.Id == series.Id);
        check("seri kaldi, silinen taraf bos", kept.PlayerAId is null && kept.PlayerBId == b.Id && kept.LeaverId is null,
            "A=" + kept.PlayerAId + " B=" + kept.PlayerBId + " leaver=" + kept.LeaverId);
        check("digeri yerinde", db.Users.Any(u => u.Id == b.Id), "");
        check("olmayan hesabi silmek false", !users.DeleteAccountAsync(a.Id, default).Result, "");

        var again = users.SignInAsync(new ExternalIdentity(LoginProviders.Facebook, "f-a", "a@example.com", true, "A"), default).Result;
        check("ayni kisi yeniden girerse yeni, bos bir hesap", again.Id != a.Id && again.Username is null, "");
    }
}
