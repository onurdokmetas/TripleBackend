using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Services;

/// <summary>
/// One account per person, joined by verified e-mail: Google and Facebook with the same address
/// are the same player; a Facebook account without one stands alone; the dev sign-in never joins.
/// </summary>
public static class AccountLinkTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Console.WriteLine();
        Console.WriteLine("=== Hesap birlestirme: ayni dogrulanmis e-posta ayni oyuncu ===");

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();

        var users = new UserService(db);
        var picture = new PictureData([1, 2, 3], "image/jpeg");

        var google = users.SignInAsync(new ExternalIdentity(LoginProviders.Google, "g-1", "Onur@Example.com ",
            true, "Onur Google", PictureUrl: "https://lh3.googleusercontent.com/a/x=s96-c"), default).Result;
        check("google ile hesap acildi", db.Users.Count() == 1 && db.UserLogins.Count() == 1, "");
        check("e-posta normallesti", google.EmailNormalized == "onur@example.com", "deger=" + google.EmailNormalized);

        var facebook = users.SignInAsync(new ExternalIdentity(LoginProviders.Facebook, "f-1", "onur@example.com",
            true, "Onur Facebook", Picture: picture), default).Result;
        check("ayni e-postali facebook ayni hesaba baglandi", facebook.Id == google.Id && users.LastSignInLinked,
            "google=" + google.Id + " facebook=" + facebook.Id);
        check("hesabin iki giris yolu var", db.UserLogins.Count(l => l.UserId == google.Id) == 2, "");
        check("facebook resmi sunucuda saklandi", db.UserPictures.Count() == 1, "");
        check("resim adresi sunucunun, hesap kimligini icermiyor",
            facebook.PictureUrl!.StartsWith("/api/pictures/") && !facebook.PictureUrl.Contains(google.Id.ToString()),
            "adres=" + facebook.PictureUrl);

        var again = users.SignInAsync(new ExternalIdentity(LoginProviders.Facebook, "f-1", "yeni@example.com",
            true, "Onur", Picture: picture), default).Result;
        check("facebook e-postasi degisse de ayni hesap", again.Id == google.Id && !users.LastSignInLinked, "");
        check("hesabin e-postasi degismedi", again.EmailNormalized == "onur@example.com", "deger=" + again.EmailNormalized);

        var backToGoogle = users.SignInAsync(new ExternalIdentity(LoginProviders.Google, "g-1", "onur@example.com",
            true, "Onur", PictureUrl: "https://lh3.googleusercontent.com/a/y=s96-c"), default).Result;
        check("google ile donunce resim google'inki", backToGoogle.PictureUrl!.Contains("googleusercontent"), "");

        var noEmail = users.SignInAsync(new ExternalIdentity(LoginProviders.Facebook, "f-2", null,
            false, "Telefonlu", Picture: null), default).Result;
        check("e-postasiz facebook ayri hesap", noEmail.Id != google.Id && noEmail.EmailNormalized is null, "");

        var dev = users.SignInAsync(new ExternalIdentity(LoginProviders.Dev, "dev|onur@example.com", "onur@example.com",
            false, "Dev"), default).Result;
        check("dev girisi ayni e-postayla bile birlesmez", dev.Id != google.Id && dev.EmailNormalized is null, "");

        var otherGoogle = users.SignInAsync(new ExternalIdentity(LoginProviders.Google, "g-2", "baska@example.com",
            true, "Baska"), default).Result;
        check("baska e-posta yeni hesap", otherGoogle.Id != google.Id, "");
        check("toplam hesap", db.Users.Count() == 4, "adet=" + db.Users.Count());

        var legacy = users.UpsertFromGoogleAsync(new GoogleIdentity("g-1", "onur@example.com", "Onur", null), default).Result;
        check("eski google yolu ayni hesabi buluyor", legacy.Id == google.Id, "");
    }
}
