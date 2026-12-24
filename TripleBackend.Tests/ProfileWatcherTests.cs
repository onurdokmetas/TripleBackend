using TripleBackend.Services;

/// <summary>
/// Who is looking at whose profile: one profile per watcher, the latest one replacing the last,
/// and gone when they leave it.
/// </summary>
public static class ProfileWatcherTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();

        Console.WriteLine();
        Console.WriteLine("=== Profil izleme: acik profil cevrimici degisikligini duyar ===");

        var watchers = new ProfileWatchers();

        watchers.Watch(a, c);
        watchers.Watch(b, c);
        check("iki kisi ayni profile bakiyor", watchers.WatchersOf(c).Length == 2, "");

        watchers.Watch(a, d);
        check("yeni profil eskisinin yerini aliyor", watchers.WatchersOf(c).Single() == b
            && watchers.WatchersOf(d).Single() == a, "");

        watchers.Forget(b);
        check("profilden cikan artik duymuyor", watchers.WatchersOf(c).Length == 0, "");

        watchers.Forget(b);
        check("iki kez cikmak zararsiz", watchers.WatchersOf(d).Single() == a, "");
    }
}
