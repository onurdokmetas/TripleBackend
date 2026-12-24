using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

/// <summary>One line of a conversation, as the screen draws it.</summary>
public sealed record ConversationLineDto(bool Mine, string Text, DateTimeOffset At);

public sealed record ConversationDto(ConversationLineDto[] Messages);

/// <summary>One friend with messages waiting, for the menu badge and the social screen's rows.</summary>
public sealed record UnreadSenderDto(Guid UserId, string? Username, int Count);

public sealed record UnreadDto(UnreadSenderDto[] Senders);

public enum MessageSendOutcome
{
    Sent,

    /// <summary>Nothing left once cleaned.</summary>
    Empty,

    /// <summary>Not friends -- the only people who can write to each other.</summary>
    NotFriends,

    /// <summary>One of the two has chat switched off in settings.</summary>
    ChatOff,

    /// <summary>Faster than match chat allows.</summary>
    TooFast
}

public sealed record MessageSendResult(MessageSendOutcome Outcome, ConversationLineDto? Message);

public interface IDirectMessageService
{
    /// <summary>
    /// Writes a message to a friend. Refused unless the two are friends and neither has chat
    /// off; bounded in length and pace exactly as match chat is.
    /// </summary>
    Task<MessageSendResult> SendAsync(Guid senderId, Guid recipientId, string? text, CancellationToken ct);

    /// <summary>
    /// The conversation with a friend, oldest first, and everything in it that was waiting for
    /// this player marked read. Null when the two are not friends.
    /// </summary>
    Task<ConversationDto?> ConversationAsync(Guid userId, Guid friendId, CancellationToken ct);

    /// <summary>Deletes everything the two ever wrote to each other. Used when a friendship ends.</summary>
    Task DeleteConversationAsync(Guid a, Guid b, CancellationToken ct);

    /// <summary>
    /// Who has written to this player that they have not read yet, one entry per friend, the
    /// friend who wrote last first. Friends only: a conversation dies with the friendship, but
    /// this does not trust that and asks.
    /// </summary>
    Task<UnreadDto> UnreadAsync(Guid userId, CancellationToken ct);
}

public sealed class DirectMessageService(AppDbContext db, TimeProvider? time = null) : IDirectMessageService
{
    public const int MaxLength = ChatText.MaxLength;

    /// <summary>The user's numbers: the last hundred of a conversation, none older than thirty days.</summary>
    public const int KeepPerConversation = 100;
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    /// <summary>The pace match chat is held to.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly TimeProvider clock = time ?? TimeProvider.System;

    public async Task<MessageSendResult> SendAsync(Guid senderId, Guid recipientId, string? text,
                                                   CancellationToken ct)
    {
        var clean = ChatText.Clean(text);
        if (clean.Length == 0) return new MessageSendResult(MessageSendOutcome.Empty, null);

        if (!await FriendsAsync(senderId, recipientId, ct))
            return new MessageSendResult(MessageSendOutcome.NotFriends, null);

        // Both settings, read here rather than trusted from either client: the recipient is
        // usually not connected, and theirs is exactly the one that matters.
        var modes = await db.Users
            .Where(u => u.Id == senderId || u.Id == recipientId)
            .Select(u => u.ChatMode)
            .ToListAsync(ct);

        if (modes.Count < 2 || modes.Any(m => !ChatModes.AllowsFriendMessages(m)))
            return new MessageSendResult(MessageSendOutcome.ChatOff, null);

        var now = clock.GetUtcNow().UtcDateTime;

        var last = await db.DirectMessages
            .Where(m => m.SenderId == senderId && m.RecipientId == recipientId)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => (DateTime?)m.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (last is not null && now - last.Value < Interval)
            return new MessageSendResult(MessageSendOutcome.TooFast, null);

        db.DirectMessages.Add(new DirectMessage
        {
            Id = Guid.CreateVersion7(),
            SenderId = senderId,
            RecipientId = recipientId,
            Text = clean,
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);

        await PruneAsync(senderId, recipientId, now, ct);

        return new MessageSendResult(MessageSendOutcome.Sent, new ConversationLineDto(true, clean, Utc(now)));
    }

    public async Task<ConversationDto?> ConversationAsync(Guid userId, Guid friendId, CancellationToken ct)
    {
        if (!await FriendsAsync(userId, friendId, ct)) return null;

        var now = clock.GetUtcNow().UtcDateTime;
        var since = now - Retention;

        var rows = await Pair(userId, friendId)
            .Where(m => m.CreatedAt > since)
            .OrderByDescending(m => m.CreatedAt)
            .Take(KeepPerConversation)
            .ToListAsync(ct);

        // Read the moment it is opened: the screen showing it is how the player reads it.
        var unread = rows.Where(m => m.RecipientId == userId && m.ReadAt is null).ToList();
        if (unread.Count > 0)
        {
            foreach (var m in unread) m.ReadAt = now;
            await db.SaveChangesAsync(ct);
        }

        var lines = rows
            .OrderBy(m => m.CreatedAt)
            .Select(m => new ConversationLineDto(m.SenderId == userId, m.Text, Utc(m.CreatedAt)))
            .ToArray();

        return new ConversationDto(lines);
    }

    public Task DeleteConversationAsync(Guid a, Guid b, CancellationToken ct) =>
        Pair(a, b).ExecuteDeleteAsync(ct);

    public async Task<UnreadDto> UnreadAsync(Guid userId, CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime - Retention;

        var waiting = await db.DirectMessages
            .Where(m => m.RecipientId == userId && m.ReadAt == null && m.CreatedAt > since)
            .GroupBy(m => m.SenderId)
            .Select(g => new { SenderId = g.Key, Count = g.Count(), Last = g.Max(m => m.CreatedAt) })
            .ToListAsync(ct);

        if (waiting.Count == 0) return new UnreadDto([]);

        var ids = waiting.Select(w => w.SenderId).ToList();

        var friendIds = await db.Friendships
            .Where(f => f.Status == FriendshipStatus.Accepted
                     && ((f.RequesterId == userId && ids.Contains(f.AddresseeId))
                      || (f.AddresseeId == userId && ids.Contains(f.RequesterId))))
            .Select(f => f.RequesterId == userId ? f.AddresseeId : f.RequesterId)
            .ToListAsync(ct);

        var names = await db.Users
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Username })
            .ToDictionaryAsync(u => u.Id, u => u.Username, ct);

        var senders = waiting
            .Where(w => friendIds.Contains(w.SenderId))
            .OrderByDescending(w => w.Last)
            .Select(w => new UnreadSenderDto(w.SenderId, names.GetValueOrDefault(w.SenderId), w.Count))
            .ToArray();

        return new UnreadDto(senders);
    }

    //Read back as UTC whatever the store handed over: SQLite gives an unspecified kind.
    private static DateTimeOffset Utc(DateTime at) =>
        new(DateTime.SpecifyKind(at, DateTimeKind.Utc), TimeSpan.Zero);

    private IQueryable<DirectMessage> Pair(Guid a, Guid b) =>
        db.DirectMessages.Where(m => (m.SenderId == a && m.RecipientId == b)
                                  || (m.SenderId == b && m.RecipientId == a));

    private Task<bool> FriendsAsync(Guid a, Guid b, CancellationToken ct) =>
        db.Friendships.AnyAsync(f => f.Status == FriendshipStatus.Accepted
                                  && ((f.RequesterId == a && f.AddresseeId == b)
                                   || (f.RequesterId == b && f.AddresseeId == a)), ct);

    /// <summary>
    /// Keeps the store to the user's bounds on every write, which is the only time it grows:
    /// this conversation to its last hundred, and everything anywhere to thirty days.
    /// </summary>
    private async Task PruneAsync(Guid a, Guid b, DateTime now, CancellationToken ct)
    {
        var excess = await Pair(a, b)
            .OrderByDescending(m => m.CreatedAt)
            .Skip(KeepPerConversation)
            .Select(m => m.Id)
            .ToListAsync(ct);

        if (excess.Count > 0)
            await db.DirectMessages.Where(m => excess.Contains(m.Id)).ExecuteDeleteAsync(ct);

        var cutoff = now - Retention;
        await db.DirectMessages.Where(m => m.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
    }
}
