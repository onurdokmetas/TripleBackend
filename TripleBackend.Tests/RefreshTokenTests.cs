using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TripleBackend.Data;
using TripleBackend.Models;
using TripleBackend.Services;

/// <summary>
/// The refresh token: what makes a sign-in last. Unlike the rest of the suite these need a
/// database, because the whole mechanism is rows -- a token is only worth what the row behind
/// it says. SQLite in memory rather than Postgres: the logic under test is EF and C#, and a
/// test that needs a server running is a test that stops being run.
/// </summary>
public static class RefreshTokenTests
{
    private sealed class Harness : IDisposable
    {
        private readonly SqliteConnection _connection;

        public AppDbContext Db { get; }
        public RefreshTokenService Service { get; }
        public User User { get; }

        public Harness(int refreshLifetimeDays = 90)
        {
            // Shared cache keeps the schema alive for as long as the connection is open, which
            // is what makes an in-memory database usable across contexts.
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;

            Db = new AppDbContext(options);
            Db.Database.EnsureCreated();

            User = new User
            {
                Id = Guid.NewGuid(),
                GoogleSubject = "test|" + Guid.NewGuid(),
                Email = "player@example.com",
                DisplayName = "Player"
            };

            Db.Users.Add(User);
            Db.SaveChanges();

            var jwt = Microsoft.Extensions.Options.Options.Create(new TripleBackend.Options.JwtOptions
            {
                Issuer = "test",
                Audience = "test",
                SigningKey = new string('k', 32),
                RefreshLifetimeDays = refreshLifetimeDays
            });

            Service = new RefreshTokenService(Db, jwt, NullLogger<RefreshTokenService>.Instance);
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
        Console.WriteLine("=== Refresh token: verilmesi ve bozdurulmasi ===");
        {
            using var h = new Harness();

            var issued = h.Service.IssueAsync(h.User, default).GetAwaiter().GetResult();

            check("token verildi", !string.IsNullOrWhiteSpace(issued.Token), issued.Token?.Length + " karakter");
            check("omru ileride", issued.ExpiresAt > DateTimeOffset.UtcNow.AddDays(89), "");

            // The point of hashing: the value handed to the client is not in the table.
            var rows = h.Db.RefreshTokens.AsNoTracking().ToList();
            check("tabloda tek satir", rows.Count == 1, "" + rows.Count);
            check("ham token saklanmiyor", rows[0].TokenHash != issued.Token, "");
            check("saklanan sey SHA-256'si", rows[0].TokenHash == RefreshTokenService.Hash(issued.Token), "");
            check("satir kendi ailesinin kokü", rows[0].FamilyId == rows[0].Id, "");

            var result = h.Service.RedeemAsync(issued.Token, default).GetAwaiter().GetResult();

            check("bozdurma basarili", result.Succeeded, "" + result.Failure);
            check("dogru kullanici dondu", result.User?.Id == h.User.Id, "");
            check("yeni token eskisinden farkli", result.Token!.Token != issued.Token, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Rotasyon: eski token olur, yenisi yasar ===");
        {
            using var h = new Harness();

            var first = h.Service.IssueAsync(h.User, default).GetAwaiter().GetResult();
            var second = h.Service.RedeemAsync(first.Token, default).GetAwaiter().GetResult().Token!;

            // Not ordered: the rows are found by hash below, and SQLite cannot ORDER BY a
            // DateTimeOffset -- a limit of this harness, not of the code under test.
            var rows = h.Db.RefreshTokens.AsNoTracking().ToList();
            check("iki satir var", rows.Count == 2, "" + rows.Count);

            var oldRow = rows.Single(r => r.TokenHash == RefreshTokenService.Hash(first.Token));
            var newRow = rows.Single(r => r.TokenHash == RefreshTokenService.Hash(second.Token));

            check("eski satir iptal edildi", oldRow.RevokedAt != null, "");
            check("eski satir yenisini isaret ediyor", oldRow.ReplacedBy == newRow.Id, "");
            check("yeni satir canli", newRow.IsActive(DateTimeOffset.UtcNow), "");
            check("aile korunuyor", newRow.FamilyId == oldRow.FamilyId, "");

            var third = h.Service.RedeemAsync(second.Token, default).GetAwaiter().GetResult();
            check("yeni token bozdurulabiliyor", third.Succeeded, "" + third.Failure);
        }

        Console.WriteLine();
        Console.WriteLine("=== Yeniden kullanim: tum aile dusuyor ===");
        {
            using var h = new Harness();

            var first = h.Service.IssueAsync(h.User, default).GetAwaiter().GetResult();
            var second = h.Service.RedeemAsync(first.Token, default).GetAwaiter().GetResult().Token!;

            // The stolen copy: a token that was already spent, presented again.
            var replay = h.Service.RedeemAsync(first.Token, default).GetAwaiter().GetResult();

            check("yeniden kullanim reddedildi", !replay.Succeeded, "");
            check("sebep yeniden kullanim", replay.Failure == RefreshFailure.Reused, "" + replay.Failure);

            // And the consequence that matters: the thief's replay also kills the real
            // client's live token, so the session cannot be shared.
            var afterwards = h.Service.RedeemAsync(second.Token, default).GetAwaiter().GetResult();
            check("gecerli token da artik olu", !afterwards.Succeeded, "");
            check("sebep iptal", afterwards.Failure == RefreshFailure.Revoked, "" + afterwards.Failure);

            var live = h.Db.RefreshTokens.AsNoTracking().Count(t => t.RevokedAt == null);
            check("ailede canli token kalmadi", live == 0, "" + live);
        }

        Console.WriteLine();
        Console.WriteLine("=== Bilinmeyen, suresi gecmis ve cikis yapilmis tokenlar ===");
        {
            using var h = new Harness();

            var unknown = h.Service.RedeemAsync("bunu-kimse-vermedi", default).GetAwaiter().GetResult();
            check("bilinmeyen token reddedildi", !unknown.Succeeded, "");
            check("sebep bilinmiyor", unknown.Failure == RefreshFailure.Unknown, "" + unknown.Failure);

            var empty = h.Service.RedeemAsync("", default).GetAwaiter().GetResult();
            check("bos token reddedildi", !empty.Succeeded && empty.Failure == RefreshFailure.Unknown, "");

            // Expiry is read off the row, so the clock is moved by editing the row rather than
            // by waiting: the same check the service does, without a ninety day test.
            var issued = h.Service.IssueAsync(h.User, default).GetAwaiter().GetResult();
            var row = h.Db.RefreshTokens.Single(t => t.TokenHash == RefreshTokenService.Hash(issued.Token));
            row.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            h.Db.SaveChanges();

            var expired = h.Service.RedeemAsync(issued.Token, default).GetAwaiter().GetResult();
            check("suresi gecmis token reddedildi", !expired.Succeeded, "");
            check("sebep sure", expired.Failure == RefreshFailure.Expired, "" + expired.Failure);
        }

        Console.WriteLine();
        Console.WriteLine("=== Cikis: token ve zinciri kapaniyor ===");
        {
            using var h = new Harness();

            var first = h.Service.IssueAsync(h.User, default).GetAwaiter().GetResult();
            var second = h.Service.RedeemAsync(first.Token, default).GetAwaiter().GetResult().Token!;

            bool revoked = h.Service.RevokeAsync(second.Token, default).GetAwaiter().GetResult();
            check("cikis token'i buldu", revoked, "");

            var after = h.Service.RedeemAsync(second.Token, default).GetAwaiter().GetResult();
            check("cikistan sonra bozdurulamiyor", !after.Succeeded, "" + after.Failure);

            int live = h.Db.RefreshTokens.AsNoTracking().Count(t => t.RevokedAt == null);
            check("canli token kalmadi", live == 0, "" + live);

            bool missing = h.Service.RevokeAsync("hic-var-olmayan", default).GetAwaiter().GetResult();
            check("bilinmeyen token'da cikis false donuyor", !missing, "");
        }

        Console.WriteLine();
        Console.WriteLine("=== Iki cihaz: biri cikinca oteki devam ediyor ===");
        {
            using var h = new Harness();

            var phone = h.Service.IssueAsync(h.User, default).GetAwaiter().GetResult();
            var tablet = h.Service.IssueAsync(h.User, default).GetAwaiter().GetResult();

            h.Service.RevokeAsync(phone.Token, default).GetAwaiter().GetResult();

            var stillGood = h.Service.RedeemAsync(tablet.Token, default).GetAwaiter().GetResult();
            check("ikinci cihaz etkilenmedi", stillGood.Succeeded, "" + stillGood.Failure);

            var goneDevice = h.Service.RedeemAsync(phone.Token, default).GetAwaiter().GetResult();
            check("cikan cihaz kapandi", !goneDevice.Succeeded, "");
        }
    }
}
