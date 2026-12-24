using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Data;
using TripleBackend.Services;

/// <summary>
/// Reports the game sends about itself. What is tested is what keeps an anonymous endpoint from
/// becoming a hole: the board is kept as JSON whatever arrives, fields are capped, and the
/// per-phone and global limits hold.
/// </summary>
public static class ErrorReportTests
{
    /// <summary>
    /// SQLite cannot compare DateTimeOffset, and the limits are exactly such comparisons. Stored
    /// as a sortable number here only; Postgres compares timestamptz natively.
    /// </summary>
    private sealed class SqliteDb(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
            builder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    private static ErrorReportInput Input(string install = "install-1", string kind = "ai-no-move",
        string? state = "{\"trump\":\"Hearts\"}", string? message = "playIndex -1", string? log = null) =>
        new(install, kind, "Practice", message, "at Main.AI()", state, log, "1.0 (159)", "SM-S921B / Android 16", DateTimeOffset.UtcNow);

    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Hata raporlari ===");

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new SqliteDb(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();

        var clock = new ManualClock();
        var service = new ErrorReportService(db, NullLogger<ErrorReportService>.Instance, clock);

        var r = service.SubmitAsync(null, Input(), default).Result;
        var row = db.ErrorReports.Single();
        check("hesapsiz rapor yaziliyor", r == ErrorReportOutcome.Stored && row.UserId is null, r.ToString());
        check("tahta JSON olarak kaliyor", row.State == "{\"trump\":\"Hearts\"}", row.State);
        check("tur ve mod yaziliyor", row.Kind == "ai-no-move" && row.Mode == "Practice", row.Kind + " " + row.Mode);

        check("kurulum kimligi olmadan reddediliyor",
            service.SubmitAsync(null, Input(install: " "), default).Result == ErrorReportOutcome.Invalid, "");
        check("tur olmadan reddediliyor",
            service.SubmitAsync(null, Input(kind: ""), default).Result == ErrorReportOutcome.Invalid, "");

        // Not JSON: kept, as a JSON string, so the jsonb column never refuses the row.
        service.SubmitAsync(null, Input(install: "install-2", state: "kupa as {"), default).Wait();
        var text = db.ErrorReports.Single(e => e.InstallId == "install-2").State;
        check("JSON olmayan tahta metin olarak saklaniyor", text == "\"kupa as {\"", text);

        check("bos tahta {}", ErrorReportService.AsJson(null) == "{}" && ErrorReportService.AsJson("  ") == "{}", "");

        string huge = "{\"a\":\"" + new string('x', ErrorReportService.MaxState) + "\"}";
        var cut = ErrorReportService.AsJson(huge);
        var kept = System.Text.Json.JsonSerializer.Deserialize<string>(cut)!;
        check("cok uzun tahta kesilip metin oluyor", kept.StartsWith("{\"a\"") && kept.Length == ErrorReportService.MaxState, kept.Length.ToString());

        service.SubmitAsync(null, Input(install: "install-3", message: new string('m', 2000),
            log: "eski satir\n" + new string('l', ErrorReportService.MaxLog)), default).Wait();
        var long3 = db.ErrorReports.Single(e => e.InstallId == "install-3");
        check("mesaj kesiliyor", long3.Message.Length == ErrorReportService.MaxMessage, long3.Message.Length.ToString());
        check("logun basi atiliyor, sonu kaliyor", long3.Log!.Length == ErrorReportService.MaxLog && !long3.Log.Contains("eski"),
            long3.Log.Length.ToString());

        // Per phone: the twentieth goes in, the twenty-first does not, and a day later it does.
        for (int i = 0; i < ErrorReportService.PerInstallPerDay; i++)
            service.SubmitAsync(null, Input(install: "loop"), default).Wait();
        check("telefon basina gunluk sinir", service.SubmitAsync(null, Input(install: "loop"), default).Result == ErrorReportOutcome.Limited,
            db.ErrorReports.Count(e => e.InstallId == "loop").ToString());
        check("baska telefon etkilenmiyor", service.SubmitAsync(null, Input(install: "other"), default).Result == ErrorReportOutcome.Stored, "");

        clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        check("bir gun sonra yine kabul", service.SubmitAsync(null, Input(install: "loop"), default).Result == ErrorReportOutcome.Stored, "");

        // Everybody: the hour fills from many phones and then stops.
        clock.Advance(TimeSpan.FromHours(2));
        for (int i = 0; i < ErrorReportService.AllPerHour; i++)
            service.SubmitAsync(null, Input(install: "flood-" + i), default).Wait();
        check("saatlik genel sinir", service.SubmitAsync(null, Input(install: "fresh"), default).Result == ErrorReportOutcome.Limited, "");

        clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        check("bir saat sonra yine kabul", service.SubmitAsync(null, Input(install: "fresh"), default).Result == ErrorReportOutcome.Stored, "");

        // Kept 90 days, reviewed or not, and not a moment past.
        db.ErrorReports.ExecuteDelete();
        service.SubmitAsync(null, Input(install: "old"), default).Wait();
        clock.Advance(TimeSpan.FromDays(60));
        service.SubmitAsync(null, Input(install: "young"), default).Wait();
        db.ErrorReports.Where(e => e.InstallId == "old").ExecuteUpdate(x => x.SetProperty(e => e.ReviewedAt, clock.GetUtcNow()));
        clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromMinutes(1));
        check("90 gunden genc rapor silinmiyor", service.PruneAsync(default).Result == 0 && db.ErrorReports.Count() == 2, db.ErrorReports.Count().ToString());
        clock.Advance(TimeSpan.FromMinutes(2));
        int pruned = service.PruneAsync(default).Result;
        var left = db.ErrorReports.Select(e => e.InstallId).ToList();
        check("90 gunu gecen silinir, incelenmis olsa da", pruned == 1 && left.Count == 1 && left[0] == "young", string.Join(",", left));

        // An account deleted later leaves its reports behind, without the link to it.
        var users = new UserService(db);
        var u = users.SignInAsync(new ExternalIdentity(LoginProviders.Google, "g-er", "er@example.com", true, "E"), default).Result;
        service.SubmitAsync(u.Id, Input(install: "with-account"), default).Wait();
        db.Users.Where(x => x.Id == u.Id).ExecuteDelete();
        var orphan = db.ErrorReports.AsNoTracking().Single(e => e.InstallId == "with-account");
        check("hesap silinince rapor kaliyor, hesap bagi bosaliyor", orphan.UserId is null, orphan.UserId?.ToString() ?? "null");
    }
}
