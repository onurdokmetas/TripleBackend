using Microsoft.EntityFrameworkCore;
using TripleBackend.Models;
using TripleBackend.Services;

namespace TripleBackend.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<MatchSeries> MatchSeries => Set<MatchSeries>();

    public DbSet<Friendship> Friendships => Set<Friendship>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Block> Blocks => Set<Block>();

    public DbSet<Report> Reports => Set<Report>();

    public DbSet<ErrorReport> ErrorReports => Set<ErrorReport>();
    public DbSet<UsageDay> UsageDays => Set<UsageDay>();

    public DbSet<DirectMessage> DirectMessages => Set<DirectMessage>();

    public DbSet<UserLogin> UserLogins => Set<UserLogin>();

    public DbSet<UserPicture> UserPictures => Set<UserPicture>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserLogin>(entity =>
        {
            entity.HasKey(l => l.Id);
            entity.Property(l => l.Provider).HasMaxLength(16).IsRequired();
            entity.Property(l => l.Subject).HasMaxLength(255).IsRequired();
            entity.Property(l => l.Email).HasMaxLength(320);
            entity.HasIndex(l => new { l.Provider, l.Subject }).IsUnique();
            entity.HasIndex(l => l.UserId);
            entity.HasOne(l => l.User).WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserPicture>(entity =>
        {
            entity.HasKey(p => p.UserId);
            entity.Property(p => p.Token).HasMaxLength(32).IsRequired();
            entity.HasIndex(p => p.Token).IsUnique();
            entity.Property(p => p.ContentType).HasMaxLength(64).IsRequired();
            entity.HasOne<User>().WithOne().HasForeignKey<UserPicture>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);

            entity.Property(u => u.GoogleSubject).HasMaxLength(255);
            entity.HasIndex(u => u.GoogleSubject).IsUnique();

            entity.Property(u => u.Email).HasMaxLength(320);
            entity.HasIndex(u => u.Email);

            // Unique among the accounts that have one; Postgres lets any number of rows be null.
            entity.Property(u => u.EmailNormalized).HasMaxLength(320);
            entity.HasIndex(u => u.EmailNormalized).IsUnique();

            entity.Property(u => u.DisplayName).HasMaxLength(200);
            entity.Property(u => u.PictureUrl).HasMaxLength(2048);
            entity.Property(u => u.CountryCode).HasMaxLength(2);

            entity.Property(u => u.Username).HasMaxLength(20);
            entity.Property(u => u.UsernameNormalized).HasMaxLength(20);

            // "on" for every account that exists, which is what they have all been playing with:
            // the setting lived on the device until now, and the device writes its own value
            // over this on its next sign-in.
            entity.Property(u => u.ChatMode).HasMaxLength(8).IsRequired().HasDefaultValue(ChatModes.On);

            // Spelled out so the columns carry Glickman's starting values rather than zero.
            // Accounts that already exist are backfilled by these defaults when the migration
            // adds the columns, and zero would be actively wrong, not merely unset: a deviation
            // of zero claims the system is certain of a rating it has never measured, so it
            // would never move again, and a volatility of zero puts log(0) into the solver.
            entity.Property(u => u.Rating).HasDefaultValue(Glicko2.DefaultRating);
            entity.Property(u => u.RatingDeviation).HasDefaultValue(Glicko2.DefaultDeviation);
            entity.Property(u => u.RatingVolatility).HasDefaultValue(Glicko2.DefaultVolatility);

            // Uniqueness lives on the folded form, so two names that read the same cannot both
            // exist. Filtered, because every account is null here until it picks one and null
            // is not a collision.
            entity.HasIndex(u => u.UsernameNormalized)
                  .IsUnique()
                  .HasFilter("\"UsernameNormalized\" IS NOT NULL");

            // The leaderboard orders by rating and filters on deviation, so both are in the
            // index — otherwise the top ten costs a full scan once the table grows.
            entity.HasIndex(u => new { u.Rating, u.RatingDeviation });

            entity.HasMany(u => u.Subscriptions)
                  .WithOne(s => s.User!)
                  .HasForeignKey(s => s.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(t => t.Id);

            // Every redemption is a lookup by hash, so it is the index that matters. Unique
            // because two rows with one hash would make "which token is this" unanswerable.
            entity.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(t => t.TokenHash).IsUnique();

            // Revoking a family is one statement over this index.
            entity.HasIndex(t => t.FamilyId);

            // Cascade, unlike MatchSeries: a deleted account's tokens are not evidence of
            // anything and must not outlive the account they open.
            entity.HasOne(t => t.User)
                  .WithMany()
                  .HasForeignKey(t => t.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MatchSeries>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.Property(s => s.ResultForA).HasMaxLength(8).IsRequired();
            entity.Property(s => s.EndReason).HasMaxLength(16).IsRequired();

            // Restrict rather than cascade: a series is the evidence behind two ratings, and
            // deleting an account should not quietly rewrite the other player's history.
            entity.HasOne(s => s.PlayerA)
                  .WithMany()
                  .HasForeignKey(s => s.PlayerAId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(s => s.PlayerB)
                  .WithMany()
                  .HasForeignKey(s => s.PlayerBId)
                  .OnDelete(DeleteBehavior.SetNull);

            // Both sides of "show me this player's recent series".
            entity.HasIndex(s => new { s.PlayerAId, s.EndedAt });
            entity.HasIndex(s => new { s.PlayerBId, s.EndedAt });
        });

        modelBuilder.Entity<Friendship>(entity =>
        {
            entity.HasKey(f => f.Id);

            entity.Property(f => f.Status).HasConversion<string>().HasMaxLength(16);

            entity.HasOne(f => f.Requester)
                  .WithMany()
                  .HasForeignKey(f => f.RequesterId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(f => f.Addressee)
                  .WithMany()
                  .HasForeignKey(f => f.AddresseeId)
                  .OnDelete(DeleteBehavior.Cascade);

            // One row per ordered pair. The reverse direction is checked in code before a
            // request is created, so a pair cannot end up with a row each way.
            entity.HasIndex(f => new { f.RequesterId, f.AddresseeId }).IsUnique();

            // "Who are my friends" and "who is waiting on me" both read from the addressee side.
            entity.HasIndex(f => new { f.AddresseeId, f.Status });
        });

        modelBuilder.Entity<Block>(entity =>
        {
            entity.HasKey(b => b.Id);

            entity.HasOne(b => b.Blocker)
                  .WithMany()
                  .HasForeignKey(b => b.BlockerId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(b => b.Blocked)
                  .WithMany()
                  .HasForeignKey(b => b.BlockedId)
                  .OnDelete(DeleteBehavior.Cascade);

            // One row per direction, so blocking twice is the same as blocking once and the
            // service can lean on the database rather than on checking first.
            entity.HasIndex(b => new { b.BlockerId, b.BlockedId }).IsUnique();

            // "Who have I blocked" reads the list; the queue asks it on every join.
            entity.HasIndex(b => b.BlockerId);

            // And the other direction, because avoiding a rematch has to hold whichever side
            // did the blocking -- the person who was blocked is not told, so their client
            // cannot be the one to keep them apart.
            entity.HasIndex(b => b.BlockedId);
        });

        modelBuilder.Entity<DirectMessage>(entity =>
        {
            entity.HasKey(m => m.Id);

            entity.HasOne(m => m.Sender)
                  .WithMany()
                  .HasForeignKey(m => m.SenderId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.Recipient)
                  .WithMany()
                  .HasForeignKey(m => m.RecipientId)
                  .OnDelete(DeleteBehavior.Cascade);

            // The same bound as a line of match chat.
            entity.Property(m => m.Text).HasMaxLength(DirectMessageService.MaxLength).IsRequired();

            // A conversation, newest last: both directions are read by (sender, recipient) and
            // its reverse, each against this index.
            entity.HasIndex(m => new { m.SenderId, m.RecipientId, m.CreatedAt });

            // "What is waiting for me", for the unread count.
            entity.HasIndex(m => new { m.RecipientId, m.ReadAt });

            // The thirty-day sweep.
            entity.HasIndex(m => m.CreatedAt);
        });

        modelBuilder.Entity<Report>(entity =>
        {
            entity.HasKey(r => r.Id);

            entity.HasOne(r => r.Reporter)
                  .WithMany()
                  .HasForeignKey(r => r.ReporterId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Reported)
                  .WithMany()
                  .HasForeignKey(r => r.ReportedId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.Property(r => r.ReporterUsername).HasMaxLength(64);
            entity.Property(r => r.ReportedUsername).HasMaxLength(64);
            entity.Property(r => r.Source).HasMaxLength(16).IsRequired();

            // jsonb so a review can read into it with the database's own operators; the messages
            // are short and there are at most a couple of dozen.
            entity.Property(r => r.Chat).HasColumnType("jsonb").IsRequired();

            // "Everything against this player", which is the question a review starts from.
            entity.HasIndex(r => r.ReportedId);

            // And the duplicate check: the same reporter on the same player a moment ago.
            entity.HasIndex(r => new { r.ReporterId, r.ReportedId, r.CreatedAt });
        });

        modelBuilder.Entity<ErrorReport>(entity =>
        {
            entity.HasKey(e => e.Id);

            // A report is about the game, so it outlives the account that sent it -- without the
            // link back to whose it was.
            entity.HasOne(e => e.User)
                  .WithMany()
                  .HasForeignKey(e => e.UserId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.Property(e => e.InstallId).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Kind).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Mode).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Message).HasMaxLength(ErrorReportService.MaxMessage).IsRequired();
            entity.Property(e => e.AppVersion).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Device).HasMaxLength(200).IsRequired();

            // jsonb, like Report.Chat, so a review can read the cards with the database's own
            // operators. The service only ever stores text that parsed as JSON.
            entity.Property(e => e.State).HasColumnType("jsonb").IsRequired();

            // The per-phone limit counts recent rows of one install.
            entity.HasIndex(e => new { e.InstallId, e.CreatedAt });

            // The global limit, and the list of new ones in order.
            entity.HasIndex(e => e.CreatedAt);
        });

        modelBuilder.Entity<UsageDay>(entity =>
        {
            // One row per install, day and mode: the game sends a whole day, and it overwrites.
            entity.HasKey(u => new { u.InstallId, u.Day, u.Mode });

            // Like an error report, the time is about the game and outlives the account.
            entity.HasOne(u => u.User)
                  .WithMany()
                  .HasForeignKey(u => u.UserId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.Property(u => u.InstallId).HasMaxLength(64).IsRequired();
            entity.Property(u => u.Mode).HasMaxLength(16).IsRequired();
            entity.Property(u => u.AppVersion).HasMaxLength(32).IsRequired();

            // The reports read a range of days, and the sweep deletes the old ones.
            entity.HasIndex(u => u.Day);

            // The limit on new rows counts the last hour.
            entity.HasIndex(u => u.CreatedAt);
        });

        modelBuilder.Entity<Subscription>(entity =>
        {
            entity.HasKey(s => s.Id);

            // Stored as text rather than int so the rows stay readable when
            // debugging store notifications straight from psql.
            entity.Property(s => s.Platform).HasConversion<string>().HasMaxLength(32);
            entity.Property(s => s.Status).HasConversion<string>().HasMaxLength(32);

            entity.Property(s => s.ProductId).HasMaxLength(255).IsRequired();
            entity.Property(s => s.OriginalTransactionId).HasMaxLength(255).IsRequired();
            entity.Property(s => s.PurchaseToken).HasMaxLength(4096);

            // A store transaction must map to exactly one row, otherwise a replayed
            // renewal notification would create duplicates and double-extend access.
            entity.HasIndex(s => new { s.Platform, s.OriginalTransactionId }).IsUnique();

            entity.HasIndex(s => new { s.UserId, s.ExpiresAt });
        });
    }
}
