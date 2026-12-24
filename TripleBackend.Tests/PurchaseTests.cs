using Google.Apis.AndroidPublisher.v3.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Data;
using TripleBackend.Models;
using TripleBackend.Options;
using TripleBackend.Services;
using Subscription = TripleBackend.Models.Subscription;

/// <summary>
/// The monthly membership. What Google says about a purchase token is faked; what is tested is
/// what the server does with it: whose it is, what it is worth, and that a renewal is the same
/// subscription rather than a second one.
/// </summary>
public static class PurchaseTests
{
    private sealed class FakePlay : IGooglePlayClient
    {
        public bool Configured = true;
        public readonly Dictionary<string, SubscriptionPurchaseV2> Tokens = new();
        public readonly List<string> Acknowledged = new();

        public bool IsConfigured => Configured;

        public Task<SubscriptionPurchaseV2?> GetSubscriptionAsync(string purchaseToken, CancellationToken ct) =>
            Task.FromResult(Tokens.TryGetValue(purchaseToken, out var p) ? p : null);

        public Task AcknowledgeAsync(string productId, string purchaseToken, CancellationToken ct)
        {
            Acknowledged.Add(purchaseToken);
            return Task.CompletedTask;
        }
    }

    private static SubscriptionPurchaseV2 Purchase(Guid owner, string state, DateTimeOffset expires,
        string product = "triplecard", string? linked = null, bool acknowledged = false, bool renewing = true) => new()
    {
        SubscriptionState = state,
        AcknowledgementState = acknowledged ? "ACKNOWLEDGEMENT_STATE_ACKNOWLEDGED" : "ACKNOWLEDGEMENT_STATE_PENDING",
        LinkedPurchaseToken = linked,
        StartTimeDateTimeOffset = expires.AddMonths(-1),
        ExternalAccountIdentifiers = new ExternalAccountIdentifiers { ObfuscatedExternalAccountId = PurchaseService.AccountTag(owner) },
        LineItems = new List<SubscriptionPurchaseLineItem>
        {
            new()
            {
                ProductId = product,
                ExpiryTimeDateTimeOffset = expires,
                AutoRenewingPlan = new AutoRenewingPlan { AutoRenewEnabled = renewing }
            }
        }
    };

    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Uyelik: Google Play satin almasi ===");

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();

        var users = new UserService(db);
        var a = users.SignInAsync(new ExternalIdentity(LoginProviders.Google, "g-pa", "pa@example.com", true, "A"), default).Result;
        var b = users.SignInAsync(new ExternalIdentity(LoginProviders.Google, "g-pb", "pb@example.com", true, "B"), default).Result;

        var play = new FakePlay();
        var entitlements = new EntitlementService(db);
        var service = new PurchaseService(db, play, Microsoft.Extensions.Options.Options.Create(new GooglePlayOptions()),
            NullLogger<PurchaseService>.Instance, entitlements);

        var now = DateTimeOffset.UtcNow;

        // The game computes the same tag (Billing.AccountTag in Unity); this value came out of the
        // editor on 30 September for this id, written in upper case there on purpose.
        check("oyunla ayni hesap etiketi", PurchaseService.AccountTag(Guid.Parse("01A0F3B3-D5CB-712B-8923-34A3AE9000F3"))
            == "245a998a45aebadfc3dd722033356925810dc81072563fe22d6afee097869d01", "");

        // Not set up yet: nothing is believed.
        play.Configured = false;
        play.Tokens["t1"] = Purchase(a.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(30));
        var r = service.VerifyGoogleAsync(a.Id, "t1", default).Result;
        check("anahtar yokken kabul edilmiyor", r.Error == PurchaseError.NotConfigured && !r.Entitlement.IsMember, r.Error.ToString());
        play.Configured = true;

        // The ordinary purchase.
        r = service.VerifyGoogleAsync(a.Id, "t1", default).Result;
        check("gecerli alim uye yapiyor", r.Error == PurchaseError.None && r.Entitlement.IsMember, r.Error.ToString());
        check("tek satir yazildi", db.Subscriptions.Count() == 1, db.Subscriptions.Count().ToString());
        check("Google'a teslim edildi bildirildi", play.Acknowledged.SequenceEqual(new[] { "t1" }), string.Join(",", play.Acknowledged));
        var row = db.Subscriptions.Single();
        check("satir anahtari jetonun ozeti", row.OriginalTransactionId == PurchaseService.TokenKey("t1") && row.OriginalTransactionId.Length == 64, row.OriginalTransactionId);

        // Sent again at the next launch: the same row, and no second acknowledgement once Google says it has one.
        play.Tokens["t1"] = Purchase(a.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(30), acknowledged: true);
        r = service.VerifyGoogleAsync(a.Id, "t1", default).Result;
        check("ayni jeton tekrar gelince yeni satir yok", db.Subscriptions.Count() == 1 && r.Entitlement.IsMember, "");
        check("ikinci kez bildirilmiyor", play.Acknowledged.Count == 1, play.Acknowledged.Count.ToString());

        // Someone else's purchase.
        r = service.VerifyGoogleAsync(b.Id, "t1", default).Result;
        check("baska hesabin alimi reddediliyor", r.Error == PurchaseError.OtherAccount && !r.Entitlement.IsMember, r.Error.ToString());

        // A token already recorded for A, now tagged for B: the row decides.
        play.Tokens["t1"] = Purchase(b.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(30), acknowledged: true);
        r = service.VerifyGoogleAsync(b.Id, "t1", default).Result;
        check("kayitli jeton baskasina gecmiyor", r.Error == PurchaseError.OtherAccount && !r.Entitlement.IsMember, r.Error.ToString());

        // Another product, and an unknown token.
        play.Tokens["t2"] = Purchase(b.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(30), product: "something_else");
        check("baska urun gecersiz", service.VerifyGoogleAsync(b.Id, "t2", default).Result.Error == PurchaseError.Invalid, "");
        check("bilinmeyen jeton gecersiz", service.VerifyGoogleAsync(b.Id, "nope", default).Result.Error == PurchaseError.Invalid, "");

        // A replaced subscription arrives with a new token linked to the old one: the same row.
        play.Tokens["t1b"] = Purchase(a.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(60), linked: "t1");
        r = service.VerifyGoogleAsync(a.Id, "t1b", default).Result;
        db.ChangeTracker.Clear();
        row = db.Subscriptions.Single();
        check("bagli yeni jeton ayni satiri guncelliyor", db.Subscriptions.Count() == 1 && row.PurchaseToken == "t1b"
            && row.ExpiresAt > now.AddDays(59), row.PurchaseToken + " " + row.ExpiresAt);

        // Cancelled: no renewal, but the month paid for stands.
        play.Tokens["t1b"] = Purchase(a.Id, "SUBSCRIPTION_STATE_CANCELED", now.AddDays(10), acknowledged: true, renewing: false);
        r = service.VerifyGoogleAsync(a.Id, "t1b", default).Result;
        check("iptal edilen uyelik donem sonuna kadar suruyor", r.Entitlement.IsMember, "");

        // Over.
        play.Tokens["t1b"] = Purchase(a.Id, "SUBSCRIPTION_STATE_EXPIRED", now.AddDays(-1), acknowledged: true, renewing: false);
        r = service.VerifyGoogleAsync(a.Id, "t1b", default).Result;
        check("suresi dolan uyelik bitiyor", !r.Entitlement.IsMember, "");

        // The refresh /api/me does: a row near its end and not checked for an hour is asked again.
        db.ChangeTracker.Clear();
        row = db.Subscriptions.Single();
        row.Status = SubscriptionStatus.Active;
        row.ExpiresAt = now.AddHours(2);
        row.UpdatedAt = now.AddHours(-2);
        db.SaveChanges();
        play.Tokens["t1b"] = Purchase(a.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(31), acknowledged: true);
        service.RefreshStaleAsync(a.Id, default).Wait();
        db.ChangeTracker.Clear();
        row = db.Subscriptions.Single();
        check("yenileme sunucuya soruldu ve ileri tasindi", row.ExpiresAt > now.AddDays(30), row.ExpiresAt.ToString()!);

        // Just checked: left alone.
        play.Tokens["t1b"] = Purchase(a.Id, "SUBSCRIPTION_STATE_EXPIRED", now.AddDays(-1), acknowledged: true);
        row.ExpiresAt = now.AddHours(2);
        db.Subscriptions.Update(row);
        db.SaveChanges();
        service.RefreshStaleAsync(a.Id, default).Wait();
        db.ChangeTracker.Clear();
        check("yeni sorulmus satira tekrar sorulmuyor", db.Subscriptions.Single().Status == SubscriptionStatus.Active, "");

        Console.WriteLine();
        Console.WriteLine("=== Uyelik: Google Play anlik bildirimleri (RTDN) ===");

        // The push body, as Pub/Sub sends it: the notification is base64 JSON inside.
        static string Push(string notificationJson) =>
            "{\"message\":{\"data\":\"" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(notificationJson))
            + "\",\"messageId\":\"1\"},\"subscription\":\"projects/triplecard/subscriptions/rtdn-test\"}";

        var n = PlayNotification.FromPushBody(Push(
            "{\"version\":\"1.0\",\"packageName\":\"site.triplecard.triplecard\",\"eventTimeMillis\":\"1\","
            + "\"subscriptionNotification\":{\"version\":\"1.0\",\"notificationType\":2,\"purchaseToken\":\"t1b\",\"subscriptionId\":\"triplecard\"}}"));
        check("abonelik bildirimi okunuyor", n is { Kind: PlayNotificationKind.Subscription, PurchaseToken: "t1b", Type: 2 }
            && n.PackageName == "site.triplecard.triplecard", n?.ToString() ?? "null");

        n = PlayNotification.FromPushBody(Push(
            "{\"packageName\":\"site.triplecard.triplecard\",\"testNotification\":{\"version\":\"1.0\"}}"));
        check("deneme bildirimi okunuyor", n is { Kind: PlayNotificationKind.Test, PurchaseToken: null }, n?.ToString() ?? "null");

        n = PlayNotification.FromPushBody(Push(
            "{\"packageName\":\"site.triplecard.triplecard\",\"voidedPurchaseNotification\":{\"purchaseToken\":\"t1b\",\"orderId\":\"GPA.1\",\"productType\":1,\"refundType\":1}}"));
        check("iade edilen abonelik okunuyor", n is { Kind: PlayNotificationKind.Voided, PurchaseToken: "t1b" }, n?.ToString() ?? "null");

        n = PlayNotification.FromPushBody(Push(
            "{\"packageName\":\"site.triplecard.triplecard\",\"voidedPurchaseNotification\":{\"purchaseToken\":\"x\",\"productType\":2}}"));
        check("tek seferlik urun iadesi islenmiyor", n is { Kind: PlayNotificationKind.Other }, n?.ToString() ?? "null");

        check("bozuk govde okunmuyor", PlayNotification.FromPushBody("{\"message\":{\"data\":\"%%%\"}}") is null
            && PlayNotification.FromPushBody("not json") is null
            && PlayNotification.FromPushBody("{}") is null, "");

        // A renewal while the game is closed: the row moves forward without the player.
        db.ChangeTracker.Clear();
        play.Tokens["t1b"] = Purchase(a.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(45), acknowledged: true);
        var outcome = service.ApplyGoogleNotificationAsync("t1b", default).Result;
        db.ChangeTracker.Clear();
        row = db.Subscriptions.Single();
        check("bildirimle yenileme satira yaziliyor", outcome == NotificationOutcome.Updated
            && row.ExpiresAt > now.AddDays(44) && row.Status == SubscriptionStatus.Active, outcome + " " + row.ExpiresAt);

        // Refunded: Google says expired, and membership ends at once.
        play.Tokens["t1b"] = Purchase(a.Id, "SUBSCRIPTION_STATE_EXPIRED", now.AddMinutes(-1), acknowledged: true, renewing: false);
        outcome = service.ApplyGoogleNotificationAsync("t1b", default).Result;
        check("iade bildirimiyle uyelik bitiyor", outcome == NotificationOutcome.Updated
            && !entitlements.GetAsync(a.Id, default).Result.IsMember, outcome.ToString());

        // A purchase the phone has not sent yet: nothing is written, nobody becomes a member.
        play.Tokens["t9"] = Purchase(b.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(30));
        outcome = service.ApplyGoogleNotificationAsync("t9", default).Result;
        check("kaydi olmayan jeton yazilmiyor", outcome == NotificationOutcome.NotRecorded
            && db.Subscriptions.Count() == 1 && !entitlements.GetAsync(b.Id, default).Result.IsMember, outcome.ToString());

        check("Google'in bilmedigi jeton gecersiz", service.ApplyGoogleNotificationAsync("nope", default).Result == NotificationOutcome.Invalid, "");

        // A row's token whose purchase now says another account: left as it is.
        play.Tokens["t1b"] = Purchase(b.Id, "SUBSCRIPTION_STATE_ACTIVE", now.AddDays(30), acknowledged: true);
        outcome = service.ApplyGoogleNotificationAsync("t1b", default).Result;
        db.ChangeTracker.Clear();
        check("baska hesaba etiketli bildirim satiri degistirmiyor", outcome == NotificationOutcome.Invalid
            && db.Subscriptions.Single().Status == SubscriptionStatus.Expired, outcome.ToString());

        play.Configured = false;
        check("anahtar yokken bildirim islenmiyor", service.ApplyGoogleNotificationAsync("t1b", default).Result == NotificationOutcome.NotConfigured, "");
        play.Configured = true;
    }
}
