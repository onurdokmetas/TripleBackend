namespace TripleBackend.Services;

/// <summary>One message as a report keeps it.</summary>
public sealed record ChatLine(Guid FromUserId, string Text, DateTimeOffset At);

/// <summary>
/// The last few messages between each pair of players, and who each player last played --
/// held in memory, for a while, and never written anywhere by this.
///
/// It exists for reports. A report cannot be judged without what was said, and a report can
/// come a moment after the words: from the end-of-match screen, or from the profile of someone
/// just played. The match itself is gone by then -- it is removed the instant it ends -- so the
/// words and the name of the opponent have to outlive it somewhere. This is that somewhere,
/// and it is deliberately small and forgetful: the design decision (37th round) is that chat is
/// not stored, and the only chat that reaches the database is chat somebody reported.
///
/// Forgets a pair once it has been quiet for <see cref="Retention"/>, and never holds more than
/// <see cref="MaxLines"/> of theirs. Everything is lost on a restart, which is the point.
/// </summary>
public interface IChatMemory
{
    /// <summary>The two have just been put in a match. Remembered as each one's last opponent.</summary>
    void Paired(Guid a, Guid b, Guid seriesId);

    /// <summary>A message went from one to the other.</summary>
    void Record(Guid fromUserId, Guid toUserId, string text);

    /// <summary>
    /// Who this player last played, and in which series, if that was recent. The end screen's
    /// report asks this, because by then there is no live match to read the opponent from.
    /// </summary>
    (Guid OpponentId, Guid SeriesId)? LastOpponent(Guid userId);

    /// <summary>The pair's messages still held, oldest first. Either order of the two ids.</summary>
    IReadOnlyList<ChatLine> Recent(Guid a, Guid b);
}

public sealed class ChatMemory(TimeProvider? time = null) : IChatMemory
{
    /// <summary>
    /// Long enough to cover the end screen and a look at the opponent's profile straight after;
    /// short enough that the memory stays what it says it is.
    /// </summary>
    public static readonly TimeSpan Retention = TimeSpan.FromMinutes(30);

    /// <summary>
    /// "The last few messages". At the server's one-message-per-interval pace this is well over
    /// a minute of conversation, which is the part a report is about.
    /// </summary>
    public const int MaxLines = 20;

    private sealed class Conversation
    {
        public readonly Queue<ChatLine> Lines = new();
        public DateTimeOffset LastActive;
    }

    private readonly Dictionary<(Guid, Guid), Conversation> conversations = [];
    private readonly Dictionary<Guid, (Guid OpponentId, Guid SeriesId, DateTimeOffset At)> lastOpponent = [];
    private readonly Lock gate = new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    //One key per pair, whichever of the two is asking.
    private static (Guid, Guid) Key(Guid a, Guid b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);

    public void Paired(Guid a, Guid b, Guid seriesId)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            lastOpponent[a] = (b, seriesId, now);
            lastOpponent[b] = (a, seriesId, now);
            Prune(now);
        }
    }

    public void Record(Guid fromUserId, Guid toUserId, string text)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            var key = Key(fromUserId, toUserId);

            if (!conversations.TryGetValue(key, out var conversation))
            {
                conversation = new Conversation();
                conversations[key] = conversation;
            }

            conversation.Lines.Enqueue(new ChatLine(fromUserId, text, now));
            while (conversation.Lines.Count > MaxLines) conversation.Lines.Dequeue();
            conversation.LastActive = now;

            Prune(now);
        }
    }

    public (Guid OpponentId, Guid SeriesId)? LastOpponent(Guid userId)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            Prune(now);

            return lastOpponent.TryGetValue(userId, out var last) ? (last.OpponentId, last.SeriesId) : null;
        }
    }

    public IReadOnlyList<ChatLine> Recent(Guid a, Guid b)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            Prune(now);

            return conversations.TryGetValue(Key(a, b), out var conversation)
                ? conversation.Lines.ToArray()
                : [];
        }
    }

    /// <summary>
    /// Drops whatever has gone quiet. On every call rather than on a timer: the tables hold a
    /// handful of pairs, and forgetting on the way in means nothing past its time can ever be
    /// handed out. Caller holds the lock.
    /// </summary>
    private void Prune(DateTimeOffset now)
    {
        foreach (var key in conversations.Where(c => now - c.Value.LastActive > Retention)
                                         .Select(c => c.Key).ToList())
            conversations.Remove(key);

        foreach (var key in lastOpponent.Where(o => now - o.Value.At > Retention)
                                        .Select(o => o.Key).ToList())
            lastOpponent.Remove(key);
    }
}
