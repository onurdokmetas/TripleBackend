using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Data;
using TripleBackend.Services;

/// <summary>
/// Play time the game sends a day at a time. What is tested: a day overwrites rather than adds,
/// so a resend changes nothing; time never goes backwards; and the anonymous endpoint keeps to
/// its modes, its window of days, its caps and its hourly limit on new rows.
/// </summary>
public static class UsageTests
{
    /// <summary>The same stand-in as the error report tests: SQLite cannot compare DateTimeOffset.</summary>
    private sealed class SqliteDb(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
            builder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    private static UsageInput Input(string install, params UsageDayInput[] days) =>
        new(install, "1.0 (170)", days.ToList());

    private static UsageDayInput D(string day, string mode, int seconds, int entries) => new(day, mode, seconds, entries);

    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Oyun sureleri ===");

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new SqliteDb(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();

        var clock = new ManualClock(); // 26 September 2026, 12:00 UTC
        var service = new UsageService(db, NullLogger<UsageService>.Instance, clock);
        const string today = "2026-09-26";

        var r = service.SubmitAsync(null, Input("a",
            D(today, "practice", 300, 2),
            D(today, "online", 600, 1)), default).Result;
        check("iki mod yaziliyor", r == UsageOutcome.Stored && db.UsageDays.Count() == 2, r + " " + db.UsageDays.Count());

        // The same day again, further on: overwritten, not added.
        service.SubmitAsync(null, Input("a", D(today, "practice", 420, 3)), default).Wait();
        var practice = db.UsageDays.AsNoTracking().Single(u => u.InstallId == "a" && u.Mode == "practice");
        check("ayni gun ustune yaziliyor", practice.Seconds == 420 && practice.Entries == 3 && db.UsageDays.Count() == 2,
            practice.Seconds + "/" + practice.Entries);

        // A stale copy arriving late takes nothing away.
        service.SubmitAsync(null, Input("a", D(today, "practice", 100, 1)), default).Wait();
        practice = db.UsageDays.AsNoTracking().Single(u => u.InstallId == "a" && u.Mode == "practice");
        check("eski kopya sureyi geri almiyor", practice.Seconds == 420 && practice.Entries == 3, practice.Seconds.ToString());

        check("ayni gonderim iki kez bir sey degistirmiyor",
            service.SubmitAsync(null, Input("a", D(today, "practice", 420, 3)), default).Result == UsageOutcome.Stored
            && db.UsageDays.Count() == 2, "");

        var user = new UserService(db).SignInAsync(
            new ExternalIdentity(LoginProviders.Google, "g-usage", "usage@example.com", true, "U"), default).Result.Id;
        service.SubmitAsync(user, Input("a", D(today, "online", 700, 1)), default).Wait();
        var online = db.UsageDays.AsNoTracking().Single(u => u.InstallId == "a" && u.Mode == "online");
        check("giris yapilmissa hesap yaziliyor", online.UserId == user && online.Seconds == 700, online.UserId?.ToString() ?? "null");

        // The account deleted later: the time stays, without the link.
        db.Users.Where(x => x.Id == user).ExecuteDelete();
        online = db.UsageDays.AsNoTracking().Single(u => u.InstallId == "a" && u.Mode == "online");
        check("hesap silinince sure kaliyor, hesap bagi bosaliyor", online.UserId is null && online.Seconds == 700, online.UserId?.ToString() ?? "null");
        db.ChangeTracker.Clear();

        check("kurulum kimligi olmadan reddediliyor",
            service.SubmitAsync(null, Input(" ", D(today, "single", 10, 1)), default).Result == UsageOutcome.Invalid, "");

        service.SubmitAsync(null, Input("b",
            D(today, "poker", 10, 1),
            D(today, "queue", 30, 2),
            D(today, "howtoplay", 40, 1),
            D(today, "SINGLE", 50, 1),
            D("26.09.2026", "training", 10, 1),
            D("2026-09-28", "other", 10, 1),
            D("2026-08-26", "other", 10, 1),
            D("2026-08-27", "other", 10, 1),
            D("2026-09-27", "other", 10, 1)), default).Wait();
        var b = db.UsageDays.AsNoTracking().Where(u => u.InstallId == "b").OrderBy(u => u.Day).ToList();
        check("kuyruk ve nasil oynanir kabul; bilinmeyen mod, bozuk tarih ve pencere disi gunler atiliyor",
            b.Count == 5 && b[0].Day == new DateOnly(2026, 8, 27) && b.Any(u => u.Mode == "single")
            && b.Any(u => u.Mode == "queue" && u.Seconds == 30) && b.Any(u => u.Mode == "howtoplay" && u.Seconds == 40)
            && b[4].Day == new DateOnly(2026, 9, 27),
            string.Join(", ", b.Select(u => u.Day + " " + u.Mode)));

        // The lesson's furthest step: kept like any part, and a lower one arriving later -- a
        // replay of the lesson the same day -- does not take it back.
        service.SubmitAsync(null, Input("t", D(today, "trainingstep", 0, 9)), default).Wait();
        service.SubmitAsync(null, Input("t", D(today, "trainingstep", 0, 4)), default).Wait();
        var step = db.UsageDays.AsNoTracking().SingleOrDefault(u => u.InstallId == "t" && u.Mode == "trainingstep");
        check("egitim adimi kabul ediliyor, geri gitmiyor", step != null && step.Entries == 9 && step.Seconds == 0,
            step == null ? "yok" : step.Entries + "/" + step.Seconds);

        service.SubmitAsync(null, Input("c", D(today, "single", 999_999, 99_999), D(today, "practice", -5, -1)), default).Wait();
        var c = db.UsageDays.AsNoTracking().Where(u => u.InstallId == "c").ToList();
        check("sure ve giris sayisi sinirlaniyor",
            c.Single(u => u.Mode == "single").Seconds == UsageService.MaxSeconds
            && c.Single(u => u.Mode == "single").Entries == UsageService.MaxEntries
            && c.Single(u => u.Mode == "practice").Seconds == 0,
            string.Join(", ", c.Select(u => u.Mode + " " + u.Seconds)));

        // New rows are limited per hour; rows already there still update. "a" has two this hour.
        db.UsageDays.Where(u => u.InstallId != "a").ExecuteDelete();
        var filler = Enumerable.Range(0, UsageService.NewRowsPerHour - 3).Select(i => new TripleBackend.Models.UsageDay
        {
            InstallId = "fill-" + i, Day = new DateOnly(2026, 9, 26), Mode = "other",
            AppVersion = "", CreatedAt = clock.GetUtcNow(), UpdatedAt = clock.GetUtcNow()
        });
        db.UsageDays.AddRange(filler);
        db.SaveChanges();
        db.ChangeTracker.Clear();

        check("saatlik sinirin altinda yeni satir giriyor",
            service.SubmitAsync(null, Input("d", D(today, "single", 10, 1)), default).Result == UsageOutcome.Stored, "");
        check("saatlik sinirda yeni satir girmiyor",
            service.SubmitAsync(null, Input("e", D(today, "single", 10, 1)), default).Result == UsageOutcome.Limited
            && !db.UsageDays.Any(u => u.InstallId == "e"), "");
        check("sinirda var olan satir yine guncelleniyor",
            service.SubmitAsync(null, Input("a", D(today, "practice", 900, 4)), default).Result == UsageOutcome.Stored
            && db.UsageDays.AsNoTracking().Single(u => u.InstallId == "a" && u.Mode == "practice").Seconds == 900, "");

        clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        check("bir saat sonra yine yeni satir giriyor",
            service.SubmitAsync(null, Input("e", D(today, "single", 10, 1)), default).Result == UsageOutcome.Stored, "");

        // Kept a year: the day 365 days back stays, the one before it goes.
        db.UsageDays.ExecuteDelete();
        service.SubmitAsync(null, Input("old", D(today, "other", 1, 1)), default).Wait();
        clock.Advance(TimeSpan.FromDays(UsageService.RetentionDays));
        int pruned = service.PruneAsync(default).Result;
        check("365 gun once kaliyor", pruned == 0 && db.UsageDays.Count() == 1, pruned.ToString());
        clock.Advance(TimeSpan.FromDays(1));
        pruned = service.PruneAsync(default).Result;
        check("366 gun once siliniyor", pruned == 1 && !db.UsageDays.Any(), pruned.ToString());
    }
}
