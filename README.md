# Triple Backend

[Türkçe](#türkçe)

[![CI](https://github.com/onurdokmetas/TripleBackend/actions/workflows/ci.yml/badge.svg)](https://github.com/onurdokmetas/TripleBackend/actions/workflows/ci.yml)

The multiplayer server behind **Triple** (Turkish: *Üçlü*), a two-player trick-taking card game for Android where the 3 is the strongest card. It runs live matches over SignalR, rates players with Glicko-2, and handles accounts, friends, chat and Google Play subscriptions.

The game client is built with Unity and is not part of this repository. More about the game: [triplecard.site](https://triplecard.site/)

**Stack:** C# · .NET 10 · ASP.NET Core · SignalR · EF Core · PostgreSQL · Docker · GitHub Actions

## Features

- **Live matches:** queue, friend invites, rematches, and reconnecting to a match in progress
- **Rating:** Glicko-2 ratings and a leaderboard
- **Accounts:** Google and Facebook sign-in, JWT access tokens, rotating refresh tokens, account deletion
- **Social:** friends, in-match chat, direct messages, blocking and reporting
- **Subscriptions:** Google Play purchase verification and real-time notifications through Pub/Sub

## Architecture

```mermaid
flowchart LR
    Client[Unity client] -->|HTTPS + WebSocket| Nginx
    Nginx --> API[REST controllers]
    Nginx --> Hub[SignalR GameHub]
    Hub --> Live[In-memory queue and matches]
    API --> DB[(PostgreSQL)]
    Hub --> DB
    Live -->|finished series| DB
    API --> Google[Google Play and sign-in]
```

REST handles everything that is a plain request, such as sign-in, friends and the leaderboard. The hub at `/hubs/game` handles everything that happens live.

## Design decisions

- **The server owns the game.** Clients send moves, and the server checks them. Each player receives only their own view: the opponent's hand is a card count, and the undealt deck is never sent.
- **The shuffle is unpredictable.** Fisher-Yates with a cryptographic random source, so nobody can guess the opponent's cards from a seed.
- **The move clock waits for the animation.** A turn starts when the client reports that its board is ready, with an upper limit so that a silent client cannot stall the match.
- **A dropped connection is not a lost match.** The game carries on while a player is away, and they can come back. They lose after 30 seconds away at once, or 60 seconds in total in one hand.
- **Matchmaking is first come, first served.** Ratings feed the leaderboard, not the pairing. Players who blocked each other are kept apart for 10 seconds, then paired with chat closed if nobody else has come.
- **Ratings change per series, not per hand.** One hand depends heavily on the cards dealt. A series ends when someone reaches 5 games or the players stop.
- **Live state is in memory.** This keeps the code simple and fast, but it limits the server to one instance, and a restart drops the matches in progress. Running more than one would first need shared state.

## Getting started

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and PostgreSQL.

1. Create a database:

   ```bash
   createdb triplecard_dev
   ```

2. Set the local configuration. Secrets stay outside the repository:

   ```bash
   cd TripleBackend
   dotnet user-secrets set "ConnectionStrings:Postgres" "Host=localhost;Database=triplecard_dev;Username=YOUR_USER;Password=YOUR_PASSWORD"
   dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"
   dotnet user-secrets set "Google:ClientIds:0" "YOUR_GOOGLE_CLIENT_ID"
   dotnet user-secrets set "Dev:LoginSecret" "ANY_LOCAL_SECRET"
   ```

   Any text works as the Google client ID if you only use the development sign-in below.

3. Create the tables and start the server:

   ```bash
   dotnet run --launch-profile http -- migrate
   dotnet run --launch-profile http
   ```

4. Check that it is running and can reach the database:

   ```bash
   curl http://localhost:5006/health/ready
   ```

To get a token without Google, use the development sign-in. It does not exist in production:

```bash
curl -X POST http://localhost:5006/api/auth/dev \
  -H "Content-Type: application/json" \
  -d '{"secret":"ANY_LOCAL_SECRET","email":"player@example.com"}'
```

The OpenAPI document is at `/openapi/v1.json` in development.

## Tests

The tests are a console program. Its exit code is the number of failed checks.

```bash
dotnet run --project TripleBackend.Tests
```

## Project layout

| Path | Contents |
|---|---|
| `TripleBackend/Game` | Cards, rules and the state of one hand |
| `TripleBackend/Hubs` | The SignalR hub for live play |
| `TripleBackend/Services` | Matchmaking, match flow, rating, purchases, social features |
| `TripleBackend/Controllers` | REST endpoints |
| `TripleBackend/Data`, `TripleBackend/Models` | EF Core context, entities and schema history |
| `TripleBackend.Tests` | Tests |
| `deploy` | Server setup, nginx, systemd and Kubernetes files (notes in Turkish) |

## Deployment

Every push to `main` is built and tested. If the tests pass, GitHub Actions deploys the package to the test environment. Production is started by hand and installs the same tested package, without building it again.

Both environments run on one Ubuntu server with systemd, behind nginx. CI also publishes a Docker image. The Kubernetes files are prepared and checked in CI, but not in use yet.

---

# Türkçe

**Üçlü** (İngilizce: *Triple*), Android için iki kişilik bir kâğıt oyunudur ve en güçlü kart 3'tür. Bu repo oyunun çok oyunculu sunucusudur. Canlı maçları SignalR üzerinden yürütür, oyuncuları Glicko-2 ile puanlar; hesapları, arkadaşlıkları, sohbeti ve Google Play aboneliklerini yönetir.

Oyunun istemcisi Unity ile yazıldı ve bu repoda yer almıyor. Oyun hakkında daha fazlası: [triplecard.site](https://triplecard.site/)

**Teknolojiler:** C# · .NET 10 · ASP.NET Core · SignalR · EF Core · PostgreSQL · Docker · GitHub Actions

## Özellikler

- **Canlı maçlar:** sıra, arkadaş daveti, rövanş ve süren maça yeniden bağlanma
- **Puanlama:** Glicko-2 puanı ve sıralama tablosu
- **Hesaplar:** Google ve Facebook ile giriş, JWT erişim token'ı, her kullanımda yenilenen refresh token, hesap silme
- **Sosyal:** arkadaşlar, maç içi sohbet, özel mesaj, engelleme ve şikâyet
- **Abonelik:** Google Play satın alma doğrulaması ve Pub/Sub üzerinden anlık bildirimler

## Mimari

Şema yukarıda, [Architecture](#architecture) bölümünde. Giriş, arkadaşlar ve sıralama gibi normal istekler REST ile, canlı olan her şey `/hubs/game` adresindeki SignalR hub'ı ile çalışır.

## Tasarım kararları

- **Oyunu sunucu yönetir.** İstemci hamleyi gönderir, sunucu denetler. Her oyuncu yalnızca kendi görmesi gerekeni alır: rakibin eli bir kart sayısıdır, dağıtılmamış deste hiç gönderilmez.
- **Kart karıştırma tahmin edilemez.** Fisher-Yates, kriptografik rastgele sayı kaynağıyla çalışır; kimse rakibin kartlarını bir seed'den tahmin edemez.
- **Hamle süresi animasyonu bekler.** Süre, istemci masanın hazır olduğunu bildirince başlar. Bildirim gelmezse maç takılmasın diye bir üst sınır vardır.
- **Bağlantının kopması maçı kaybettirmez.** Oyuncu uzaktayken oyun sürer ve oyuncu geri dönebilir. Tek seferde 30 saniye ya da bir elde toplam 60 saniye uzak kalan maçı kaybeder.
- **Eşleştirme geliş sırasına göredir.** Puan eşleştirmede değil, sıralama tablosunda kullanılır. Birbirini engelleyen oyuncular 10 saniye ayrı tutulur; başka kimse gelmezse sohbet kapalı olarak eşleştirilir.
- **Puan her elde değil, her seride değişir.** Tek bir el, gelen kartlara çok bağlıdır. Seri, biri 5 oyuna ulaşınca ya da oyuncular bırakınca biter.
- **Canlı durum bellekte tutulur.** Bu, kodu basit ve hızlı tutar; ama sunucu tek kopya çalışabilir ve yeniden başlatma süren maçları düşürür. Birden fazla kopya için önce ortak bir durum deposu gerekir.

## Kurulum

[.NET 10 SDK](https://dotnet.microsoft.com/download) ve PostgreSQL gerekir.

1. Veritabanını oluştur:

   ```bash
   createdb triplecard_dev
   ```

2. Yerel ayarları gir. Gizli bilgiler repoya girmez:

   ```bash
   cd TripleBackend
   dotnet user-secrets set "ConnectionStrings:Postgres" "Host=localhost;Database=triplecard_dev;Username=YOUR_USER;Password=YOUR_PASSWORD"
   dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"
   dotnet user-secrets set "Google:ClientIds:0" "YOUR_GOOGLE_CLIENT_ID"
   dotnet user-secrets set "Dev:LoginSecret" "ANY_LOCAL_SECRET"
   ```

   Yalnızca aşağıdaki geliştirici girişini kullanacaksan Google client ID yerine herhangi bir metin yazabilirsin.

3. Tabloları oluştur ve sunucuyu başlat:

   ```bash
   dotnet run --launch-profile http -- migrate
   dotnet run --launch-profile http
   ```

4. Çalıştığını ve veritabanına ulaştığını kontrol et:

   ```bash
   curl http://localhost:5006/health/ready
   ```

Google olmadan token almak için geliştirici girişini kullan. Canlı ortamda bu giriş yoktur:

```bash
curl -X POST http://localhost:5006/api/auth/dev \
  -H "Content-Type: application/json" \
  -d '{"secret":"ANY_LOCAL_SECRET","email":"player@example.com"}'
```

OpenAPI belgesi geliştirme ortamında `/openapi/v1.json` adresindedir.

## Testler

Testler bir konsol programıdır. Çıkış kodu, başarısız kontrol sayısıdır.

```bash
dotnet run --project TripleBackend.Tests
```

## Proje yapısı

| Yol | İçerik |
|---|---|
| `TripleBackend/Game` | Kartlar, kurallar ve bir elin durumu |
| `TripleBackend/Hubs` | Canlı oyun için SignalR hub'ı |
| `TripleBackend/Services` | Eşleştirme, maç akışı, puanlama, satın alma, sosyal özellikler |
| `TripleBackend/Controllers` | REST uç noktaları |
| `TripleBackend/Data`, `TripleBackend/Models` | EF Core context'i, varlıklar ve şema geçmişi |
| `TripleBackend.Tests` | Testler |
| `deploy` | Sunucu kurulumu, nginx, systemd ve Kubernetes dosyaları |

## Yayına alma

`main`'e giden her push derlenir ve test edilir. Testler geçerse GitHub Actions paketi test ortamına kurar. Canlı ortam elle başlatılır ve test edilmiş paketin aynısını yeniden derlemeden kurar.

İki ortam da tek bir Ubuntu sunucuda, nginx arkasında systemd ile çalışır. CI ayrıca bir Docker imajı yayımlar. Kubernetes dosyaları hazırdır ve CI'da denetlenir, ama henüz kullanılmıyor.
