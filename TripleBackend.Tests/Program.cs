using Microsoft.Extensions.Logging.Abstractions;
using TripleBackend.Services;

int failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine((ok ? "  GECTI  " : "  KALDI  ") + name + (detail.Length > 0 ? "  -> " + detail : ""));
    if (!ok) failures++;
}

MatchPlayer P(string name) => new(Guid.Parse(name.PadLeft(8, '0') + "-0000-0000-0000-000000000000"), name, "conn-" + name);

Console.WriteLine("=== FIFO sirasi ===");
{
    var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);

    var r1 = mm.Join(P("1"));
    Check("ilk oyuncu kuyrukta bekler", r1.Match is null && r1.Position == 1);

    var r2 = mm.Join(P("2"));
    Check("ikinci oyuncu eslesme yaratir", r2.Match is not null);
    Check("eslesme 1 ve 2 arasinda", r2.Match!.PlayerA.Email == "1" && r2.Match.PlayerB.Email == "2",
        r2.Match.PlayerA.Email + " vs " + r2.Match.PlayerB.Email);
}

Console.WriteLine();
Console.WriteLine("=== Bes oyuncu: en once giren en once eslesir ===");
{
    var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
    var pairs = new List<string>();

    foreach (var n in new[] { "1", "2", "3", "4", "5" })
    {
        var r = mm.Join(P(n));
        if (r.Match is not null) pairs.Add(r.Match.PlayerA.Email + "+" + r.Match.PlayerB.Email);
    }

    Check("iki eslesme olustu", pairs.Count == 2, string.Join(", ", pairs));
    Check("ilk eslesme 1+2", pairs.Count > 0 && pairs[0] == "1+2", pairs.Count > 0 ? pairs[0] : "-");
    Check("ikinci eslesme 3+4", pairs.Count > 1 && pairs[1] == "3+4", pairs.Count > 1 ? pairs[1] : "-");
    Check("5 kuyrukta kaldi", mm.QueueLength == 1, "uzunluk=" + mm.QueueLength);
}

Console.WriteLine();
Console.WriteLine("=== Kuyruktan cikinca sira korunur ===");
{
    var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
    mm.Join(P("1"));
    mm.Join(P("3"));   // 1 ve 3 eslesir
    mm.Join(P("4"));
    mm.Join(P("5"));   // 4 ve 5 eslesir
    mm.Join(P("6"));
    mm.Join(P("7"));   // 6 ve 7 eslesir

    mm.Join(P("8"));
    mm.Join(P("9"));   // 8 ve 9 eslesir

    mm.Join(P("2"));
    Check("tek kisi bekliyor", mm.QueueLength == 1, "uzunluk=" + mm.QueueLength);

    Check("ayrilma basarili", mm.Leave(Guid.Parse("00000002-0000-0000-0000-000000000000")));
    Check("kuyruk bosaldi", mm.QueueLength == 0, "uzunluk=" + mm.QueueLength);
    Check("olmayan oyuncu ayrilamaz", !mm.Leave(Guid.Parse("00000099-0000-0000-0000-000000000000")));
}

Console.WriteLine();
Console.WriteLine("=== Ayni oyuncu iki kez kuyruga giremez ===");
{
    var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
    mm.Join(P("1"));
    var again = mm.Join(P("1"));

    Check("ikinci giris AlreadyQueued", again.Outcome == JoinQueueOutcome.AlreadyQueued, again.Outcome.ToString());
    Check("eslesme olusmadi", again.Match is null);
    Check("kuyrukta hala tek kisi", mm.QueueLength == 1, "uzunluk=" + mm.QueueLength);
}

Console.WriteLine();
Console.WriteLine("=== Baglanti kopunca kuyruktan dusulur, mac surer ===");
{
    var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
    mm.Join(P("1"));
    var joined = mm.Join(P("2"));
    var matchId = joined.Match!.Id;

    var still = mm.HandleDisconnect(Guid.Parse("00000001-0000-0000-0000-000000000000"), "conn-1");
    Check("mac dondu", still is not null && still.Id == matchId);
    Check("rakip hala macta (kopan uzakta sayilir, bkz. AwayTests)",
        mm.FindMatchFor(Guid.Parse("00000002-0000-0000-0000-000000000000"))?.Id == matchId);

    mm.Join(P("3"));
    mm.HandleDisconnect(Guid.Parse("00000003-0000-0000-0000-000000000000"), "conn-3");
    Check("kuyruktaki kopan kuyruktan cikti", mm.QueueLength == 0, "uzunluk=" + mm.QueueLength);
}

Console.WriteLine();
Console.WriteLine("=== Eski baglantinin gec kopmasi, yeni baglantiyla kuyruga donen oyuncuyu dusurmez ===");
{
    // Arka plandaki telefonun soketi kesilir, oyun yeni baglantiyla doner ve kuyruga yeniden
    // girer; sunucu eskisinin oldugunu ancak sonra fark eder. 24 Ekim'de canlida boyle
    // "bekleniyor" diye kalinip hic eslesilmedi.
    var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
    var id = Guid.Parse("00000001-0000-0000-0000-000000000000");

    mm.Join(P("1"));
    var again = mm.Join(new MatchPlayer(id, "1", "conn-1b"));
    Check("yeni baglantiyla yeniden giris sirayi korur", again.Outcome == JoinQueueOutcome.AlreadyQueued && again.Position == 1,
        again.Outcome + " " + again.Position);

    mm.HandleDisconnect(id, "conn-1");
    Check("eski baglantinin kopmasi kuyruktan dusurmez", mm.QueueLength == 1, "uzunluk=" + mm.QueueLength);

    var paired = mm.Join(P("2"));
    Check("gelen ilk rakiple eslesir", paired.Match is not null && paired.Match.PlayerA.ConnectionId == "conn-1b",
        paired.Match?.PlayerA.ConnectionId ?? "eslesme yok");

    mm.Join(P("3"));
    mm.HandleDisconnect(Guid.Parse("00000003-0000-0000-0000-000000000000"), "conn-3x");
    Check("baska bir baglantinin kopmasi kuyruktakine dokunmaz", mm.QueueLength == 1, "uzunluk=" + mm.QueueLength);
    mm.HandleDisconnect(Guid.Parse("00000003-0000-0000-0000-000000000000"), "conn-3");
    Check("kuyruga girdigi baglanti kopunca duser", mm.QueueLength == 0, "uzunluk=" + mm.QueueLength);
}

Console.WriteLine();
Console.WriteLine("=== Online sayaci kisileri sayar, soketleri degil ===");
{
    var t = new OnlineTracker();
    var u1 = Guid.NewGuid();
    var u2 = Guid.NewGuid();

    Check("ilk baglanti yeni kisi", t.Add(u1));
    Check("ayni kisinin ikinci cihazi yeni degil", !t.Add(u1));
    Check("sayac 1", t.Count == 1, "sayac=" + t.Count);

    t.Add(u2);
    Check("sayac 2", t.Count == 2, "sayac=" + t.Count);

    Check("bir cihaz kapaninca hala online", !t.Remove(u1));
    Check("sayac hala 2", t.Count == 2, "sayac=" + t.Count);

    Check("son cihaz kapaninca cikti", t.Remove(u1));
    Check("sayac 1", t.Count == 1, "sayac=" + t.Count);
}

Console.WriteLine();
Console.WriteLine("=== Ilk hamle rastgele ve iki tarafa zit veriliyor ===");
{
    int aStarts = 0;
    const int rounds = 400;

    for (int i = 0; i < rounds; i++)
    {
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
        mm.Join(P("1"));
        var m = mm.Join(P("2")).Match!;

        if (m.PlayerAStarts) aStarts++;

        // Iki oyuncudan tam olarak biri baslamali
        if (m.StartsFirst(m.PlayerA.UserId) == m.StartsFirst(m.PlayerB.UserId))
        {
            Check("her macta tam olarak bir baslayan var", false, "tur " + i);
            break;
        }
    }

    Check("her macta tam olarak bir baslayan var", true);

    double ratio = (double)aStarts / rounds;
    // Adil bir yazi-tura 400 denemede bu araligin disina cok nadir cikar.
    Check("dagilim dengeli", ratio > 0.40 && ratio < 0.60,
        "A basladi: " + aStarts + "/" + rounds + " (" + ratio.ToString("P1") + ")");
    Check("her iki taraf da baslayabiliyor", aStarts > 0 && aStarts < rounds);
}

Console.WriteLine();
Console.WriteLine("=== Engelli kuyruk: 10 sn bekleme + tarayici ===");
{
    // 26 Eylul: 10 Eylul'de yazilan "bugunku gercek davranis" testlerinin yerini aldi. O
    // testler yumusak kuralin ULASILAMAZ oldugunu cakiyordu (eslestirme yalniz Join'den, kuyruk
    // ikiye ulastigi anda; bastaki oyuncunun tek adayi). Artik bloklu cift bekliyor, baskasi
    // gelirse o aliniyor, kimse gelmezse 10 saniye sonra tarayici eslestiriyor.
    MatchPlayer With(string name, params string[] avoid)
    {
        var set = new HashSet<Guid>();
        foreach (var a in avoid) set.Add(P(a).UserId);
        return P(name) with { Avoid = set };
    }

    var grace = MatchmakingService.BlockedPairGrace;
    Check("bekleme 10 saniye", grace == TimeSpan.FromSeconds(10), grace.ToString());

    {
        var clock = new ManualClock();
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance, clock);
        mm.Join(With("1", "2"));
        var r = mm.Join(P("2"));

        Check("bloklu cift katilir katilmaz eslesmiyor", r.Match is null, r.Match is null ? "bekliyor" : "eslesti");
        Check("ikisi de kuyrukta", mm.QueueLength == 2, "uzunluk=" + mm.QueueLength);

        clock.Advance(TimeSpan.FromSeconds(9));
        Check("9 sn: tarayici dokunmuyor", mm.PairWaiting().Count == 0);
        Check("hala iki kisi", mm.QueueLength == 2, "uzunluk=" + mm.QueueLength);

        clock.Advance(TimeSpan.FromSeconds(1));
        var swept = mm.PairWaiting();
        Check("10 sn: kimse gelmedi, eslestirildi", swept.Count == 1, "eslesme=" + swept.Count);
        Check("kuyruk bosaldi", mm.QueueLength == 0, "uzunluk=" + mm.QueueLength);
        Check("mac kayitli", swept.Count == 1 && mm.FindMatchFor(P("1").UserId) == swept[0]);
    }

    {
        // Beklerken ucuncu biri gelirse: bastaki (en uzun bekleyen) onu aliyor, FIFO korunuyor.
        var clock = new ManualClock();
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance, clock);
        mm.Join(With("1", "2"));
        mm.Join(P("2"));
        clock.Advance(TimeSpan.FromSeconds(3));
        var r = mm.Join(P("3"));

        Check("ucuncu gelince bastaki onu aliyor", r.Match is not null
            && r.Match.PlayerA.Email == "1" && r.Match.PlayerB.Email == "3",
            r.Match is null ? "eslesme yok" : r.Match.PlayerA.Email + " vs " + r.Match.PlayerB.Email);
        Check("bloklu olan kuyrukta kaldi", mm.QueueLength == 1, "uzunluk=" + mm.QueueLength);

        clock.Advance(TimeSpan.FromSeconds(60));
        Check("tek kisiyi tarayici eslestiremez", mm.PairWaiting().Count == 0);
    }

    {
        // Bekleme, cift ilk mumkun oldugu andan sayiliyor: bir dakikadir bekleyen biri,
        // engelledigi kisi gelir gelmez ona verilmiyor.
        var clock = new ManualClock();
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance, clock);
        mm.Join(With("1", "2"));
        clock.Advance(TimeSpan.FromSeconds(60));
        mm.Join(P("2"));

        Check("uzun bekleyen de 10 sn daha bekliyor", mm.PairWaiting().Count == 0);
        clock.Advance(TimeSpan.FromSeconds(10));
        Check("sonra eslesiyor", mm.PairWaiting().Count == 1);
    }

    {
        // Engel iki yonlu: engelleyen de engellenen de katilsa ayni sonuc.
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance, new ManualClock());
        mm.Join(P("1"));
        var r = mm.Join(With("2", "1"));
        Check("sonradan gelenin engeli de sayiliyor", r.Match is null && mm.QueueLength == 2,
            "uzunluk=" + mm.QueueLength);
    }

    {
        // Yeniden baglanan oyuncu yerini VE bekleme suresini koruyor.
        var clock = new ManualClock();
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance, clock);
        mm.Join(With("1", "2"));
        mm.Join(P("2"));
        clock.Advance(TimeSpan.FromSeconds(6));
        var again = mm.Join(With("1", "2") with { ConnectionId = "conn-1b" });
        Check("yeniden katilma AlreadyQueued", again.Outcome == JoinQueueOutcome.AlreadyQueued, again.Outcome.ToString());

        clock.Advance(TimeSpan.FromSeconds(4));
        var swept = mm.PairWaiting();
        Check("bekleme sifirlanmadi, 10. saniyede eslesti", swept.Count == 1, "eslesme=" + swept.Count);
        Check("yeni baglanti kullanildi", swept.Count == 1
            && (swept[0].PlayerA.ConnectionId == "conn-1b" || swept[0].PlayerB.ConnectionId == "conn-1b"));
    }

    {
        // Kuyruktan cikan bloklu oyuncu tarayiciya kalmiyor.
        var clock = new ManualClock();
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance, clock);
        mm.Join(With("1", "2"));
        mm.Join(P("2"));
        mm.Leave(P("2").UserId);
        clock.Advance(TimeSpan.FromSeconds(30));
        Check("ayrilan eslestirilmiyor", mm.PairWaiting().Count == 0 && mm.QueueLength == 1,
            "uzunluk=" + mm.QueueLength);
    }

    {
        // Blok yokken hicbir sey degismedi: aninda eslesme, FIFO, bekleme yok.
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance, new ManualClock());
        mm.Join(P("1"));
        var r = mm.Join(P("2"));
        Check("blok yokken aninda ve FIFO", r.Match is not null
            && r.Match.PlayerA.Email == "1" && r.Match.PlayerB.Email == "2",
            r.Match is null ? "eslesme yok" : r.Match.PlayerA.Email + " vs " + r.Match.PlayerB.Email);
        Check("tarayicinin yapacagi bir sey yok", mm.PairWaiting().Count == 0);
    }
}

Console.WriteLine();
Console.WriteLine("=== Sohbet anahtari seriye ait, ele degil ===");
{
    // 9 Eylul: bu tam olarak cihazda cikan hata. Anahtar Match'te duruyordu ve serideki her
    // el yeni bir Match oldugu icin ikinci oyunda sohbet geri geliyordu. Test onu tutuyor.
    var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);

    mm.Join(P("1"));
    var first = mm.Join(P("2")).Match;
    Check("ilk el olustu", first is not null);

    Check("seri sohbete acik basliyor", first!.Series.ChatOff == 0, "" + first.Series.ChatOff);

    // Bir taraf sohbeti kapatti.
    Interlocked.Exchange(ref first.Series.ChatOff, 1);

    // Sonraki el: yeni Match, ayni Series -- rematch'in yaptigi sey.
    var second = mm.CreateMatch(first.PlayerA, first.PlayerB, first.Series);

    Check("sonraki el yeni bir Match", !ReferenceEquals(second, first));
    Check("ama ayni seri", ReferenceEquals(second.Series, first.Series));
    Check("sohbet KAPALI kaliyor", second.Series.ChatOff != 0, "" + second.Series.ChatOff);

    // Ve yeni bir seri temiz basliyor: anahtar kalici bir karar degil.
    var other = mm.CreateMatch(first.PlayerA, first.PlayerB);
    Check("yeni seri sohbete acik", other.Series.ChatOff == 0, "" + other.Series.ChatOff);
    Check("yeni seri gercekten yeni", !ReferenceEquals(other.Series, first.Series));
}

Console.WriteLine("=== Sohbet bellegi: sikayet icin son mesajlar ===");
{
    // 26 Eylul, 6. adim. Sohbet kalici saklanmiyor; her ciftin son birkac mesaji bellekte bir
    // sure tutuluyor ve yalniz sikayet aninda veritabanina yaziliyor. Bu testler bellegin
    // kucuk ve unutkan kaldigini cakiyor.
    var clock = new ManualClock();
    var mem = new ChatMemory(clock);
    var a = P("1").UserId;
    var b = P("2").UserId;
    var c = P("3").UserId;

    Check("bos cift bos liste", mem.Recent(a, b).Count == 0);

    mem.Record(a, b, "selam");
    mem.Record(b, a, "merhaba");
    var lines = mem.Recent(b, a);
    Check("iki yonlu tek konusma, sira korunuyor", lines.Count == 2
        && lines[0].Text == "selam" && lines[0].FromUserId == a
        && lines[1].Text == "merhaba" && lines[1].FromUserId == b,
        string.Join(" | ", lines.Select(l => l.Text)));
    Check("baska cift ayri", mem.Recent(a, c).Count == 0);

    for (int i = 0; i < ChatMemory.MaxLines + 5; i++) mem.Record(a, b, "m" + i);
    lines = mem.Recent(a, b);
    Check("en fazla " + ChatMemory.MaxLines + " satir", lines.Count == ChatMemory.MaxLines, "sayi=" + lines.Count);
    Check("en eskiler dusuyor, en yeni kaliyor", lines[^1].Text == "m" + (ChatMemory.MaxLines + 4)
        && lines[0].Text == "m5", lines[0].Text + " .. " + lines[^1].Text);

    clock.Advance(ChatMemory.Retention - TimeSpan.FromMinutes(1));
    Check("30 dk dolmadan duruyor", mem.Recent(a, b).Count == ChatMemory.MaxLines);

    mem.Record(b, a, "son");
    clock.Advance(ChatMemory.Retention - TimeSpan.FromMinutes(1));
    Check("her mesaj suresi yeniliyor", mem.Recent(a, b).Count == ChatMemory.MaxLines);

    clock.Advance(TimeSpan.FromMinutes(2));
    Check("30 dk sessizlikten sonra unutuluyor", mem.Recent(a, b).Count == 0);

    var series = Guid.NewGuid();
    mem.Paired(a, c, series);
    var last = mem.LastOpponent(c);
    Check("son rakip iki taraf icin de", last is not null && last.Value.OpponentId == a
        && last.Value.SeriesId == series && mem.LastOpponent(a)?.OpponentId == c);

    mem.Paired(a, b, Guid.NewGuid());
    Check("yeni eslesme son rakibi degistiriyor", mem.LastOpponent(a)?.OpponentId == b);
    Check("digerinin kaydi kendi son rakibi olarak kaliyor", mem.LastOpponent(c)?.OpponentId == a);

    clock.Advance(ChatMemory.Retention + TimeSpan.FromMinutes(1));
    Check("son rakip de 30 dk sonra unutuluyor", mem.LastOpponent(a) is null && mem.LastOpponent(c) is null);
}

Console.WriteLine("=== Mac sonu sohbet: ikisi de isterse devam ===");
{
    // 26 Eylul: kullanicinin istegi. Mac bitince sohbet, iki oyuncu da "sohbete devam et"e
    // basarsa mac sonu ekraninda suruyor. Mac tablodan silindigi icin cift ayri tutuluyor.
    Match NewMatch()
    {
        var mm = new MatchmakingService(NullLogger<MatchmakingService>.Instance);
        mm.Join(P("1"));
        return mm.Join(P("2")).Match!;
    }

    var a = P("1").UserId;
    var b = P("2").UserId;
    var gap = TimeSpan.FromSeconds(1);

    {
        var chat = new AfterMatchChat(new ManualClock());
        Check("acilmamis cift yok", chat.Want(a).State == AfterMatchChatState.Unavailable);

        chat.Open(NewMatch());
        Check("baslamadan mesaj gitmiyor", chat.Recipient(a, gap) is null);

        var first = chat.Want(a);
        Check("ilk isteyen bekliyor, karsiya haber", first.State == AfterMatchChatState.Waiting && first.OpponentId == b,
            first.State.ToString());
        Check("tek taraf isteyince hala mesaj yok", chat.Recipient(a, gap) is null);

        var second = chat.Want(b);
        Check("ikincisi baslatiyor", second.State == AfterMatchChatState.Started && second.OpponentId == a,
            second.State.ToString());
        Check("mesaj karsiya gidiyor", chat.Recipient(a, gap) == b && chat.Recipient(b, gap) == a);
    }

    {
        var clock = new ManualClock();
        var chat = new AfterMatchChat(clock);
        chat.Open(NewMatch());
        chat.Want(a); chat.Want(b);

        Check("ilk mesaj gidiyor", chat.Recipient(a, gap) == b);
        Check("araliktan once ikincisi dusuyor", chat.Recipient(a, gap) is null);
        clock.Advance(gap);
        Check("aralik dolunca gidiyor", chat.Recipient(a, gap) == b);
    }

    {
        var chat = new AfterMatchChat(new ManualClock());
        var m = NewMatch();
        Interlocked.Exchange(ref m.Series.ChatOff, 1);
        chat.Open(m);
        Check("seride sohbet kapaliysa devam yok", chat.Want(a).State == AfterMatchChatState.Unavailable);
    }

    {
        var chat = new AfterMatchChat(new ManualClock());
        var m = NewMatch();
        chat.Open(m);
        chat.Want(a); chat.Want(b);

        Check("sikayet konusmayi kapatiyor, karsiya haber", chat.Silence(a) == b);
        Check("seri anahtari da kapandi", m.Series.ChatOff != 0);
        Check("sonra mesaj gitmiyor", chat.Recipient(b, gap) is null);
        Check("ikinci susturma haber vermiyor", chat.Silence(b) is null);
    }

    {
        var chat = new AfterMatchChat(new ManualClock());
        chat.Open(NewMatch());
        chat.Want(a); chat.Want(b);

        Check("ayrilan digerini soyluyor", chat.Close(a) == b);
        Check("cift gitti", chat.Recipient(b, gap) is null && chat.Want(b).State == AfterMatchChatState.Unavailable);
        Check("ikinci kapanis sessiz", chat.Close(b) is null);
    }

    {
        var chat = new AfterMatchChat(new ManualClock());
        chat.Open(NewMatch());
        chat.Want(a);
        chat.Forget(b);
        Check("yeni mac cifti sessizce bitiriyor", chat.Close(a) is null && chat.Want(a).State == AfterMatchChatState.Unavailable);
    }
}

RulesTests.Run(Check);
GameStateTests.Run(Check);
FlowTests.Run(Check);
OutcomeTests.Run(Check);
RematchTests.Run(Check);
DisplayNameTests.Run(Check);
ArabicShapingTests.Run(Check);
Glicko2Tests.Run(Check);
SeriesTests.Run(Check);
UsernameTests.Run(Check);
RefreshTokenTests.Run(Check);
FriendshipTests.Run(Check);
FriendshipTests.RunBlocks(Check);
DirectMessageTests.Run(Check);
InviteTests.Run(Check);
ProfileWatcherTests.Run(Check);
CountryTests.Run(Check);
AwayTests.Run(Check);
AccountLinkTests.Run(Check);
AccountDeletionTests.Run(Check);
PurchaseTests.Run(Check);
ErrorReportTests.Run(Check);
UsageTests.Run(Check);
AdminAlertTests.Run(Check);

Console.WriteLine();
Console.WriteLine(failures == 0 ? "TUM TESTLER GECTI" : failures + " TEST KALDI");
return failures;

/// <summary>A clock the tests move by hand, so the grace period is tested without waiting it out.</summary>
internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 9, 26, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan by) => now += by;
}
