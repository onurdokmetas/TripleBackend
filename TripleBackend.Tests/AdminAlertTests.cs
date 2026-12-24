using TripleBackend.Services;

/// <summary>
/// The admin's alerts: one of each kind per player in its quiet time, and the words they say.
/// </summary>
public static class AdminAlertTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 10, 29, 20, 0, 0, TimeSpan.Zero);

        Console.WriteLine();
        Console.WriteLine("=== Yonetici bildirimi: oyuncu basina sessiz sure ===");

        var throttle = new AlertThrottle(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(5));

        check("ilk acilis gider", throttle.ShouldSend(a, false, t0), "");
        check("baglanti kopup gelince yeniden gitmez", !throttle.ShouldSend(a, false, t0.AddMinutes(2)), "");
        check("ayni oyuncunun sirasi ayrica gider", throttle.ShouldSend(a, true, t0.AddMinutes(2)), "");
        check("baska oyuncu kendi bildirimini alir", throttle.ShouldSend(b, false, t0.AddMinutes(2)), "");
        check("siraya yeniden girmek 5 dk icinde gitmez", !throttle.ShouldSend(a, true, t0.AddMinutes(6)), "");
        check("5 dk sonra sira yeniden gider", throttle.ShouldSend(a, true, t0.AddMinutes(8)), "");
        check("30 dk sonra acilis yeniden gider", throttle.ShouldSend(a, false, t0.AddMinutes(31)), "");

        check("metin: sirada", AdminAlerts.AlertText("Şükran", true) == "Şükran sırada bekliyor", "");
        check("metin: acti", AdminAlerts.AlertText("Şükran", false) == "Şükran oyunu açtı", "");
        check("metin: adsiz", AdminAlerts.AlertText(null, false) == "Adı olmayan bir oyuncu oyunu açtı", "");
    }
}
