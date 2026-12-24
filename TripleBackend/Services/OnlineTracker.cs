using System.Collections.Concurrent;

namespace TripleBackend.Services;

public interface IOnlineTracker
{
    /// <summary>Distinct signed-in players currently holding a hub connection.</summary>
    int Count { get; }

    /// <summary>Those players. A snapshot: someone can come or go while it is read.</summary>
    IReadOnlyCollection<Guid> UserIds { get; }

    /// <summary>True when this connection brought a new player online.</summary>
    bool Add(Guid userId);

    /// <summary>True when this connection was the player's last one.</summary>
    bool Remove(Guid userId);

    /// <summary>
    /// Whether this player has the game open. Read by the friend list, which exists mainly to
    /// find someone available to play right now.
    /// </summary>
    bool IsOnline(Guid userId);
}

/// <summary>
/// Counts players, not sockets: one person with the game open on two devices still
/// counts once. Lives in memory, so the number resets when the service restarts —
/// acceptable because a restart drops every connection anyway.
/// </summary>
public sealed class OnlineTracker : IOnlineTracker
{
    private readonly ConcurrentDictionary<Guid, int> connectionsPerUser = new();

    public int Count => connectionsPerUser.Count;

    public IReadOnlyCollection<Guid> UserIds => connectionsPerUser.Keys.ToArray();

    public bool IsOnline(Guid userId) => connectionsPerUser.ContainsKey(userId);

    public bool Add(Guid userId)
    {
        bool isFirst = false;

        connectionsPerUser.AddOrUpdate(
            userId,
            _ => { isFirst = true; return 1; },
            (_, existing) => existing + 1);

        return isFirst;
    }

    public bool Remove(Guid userId)
    {
        while (true)
        {
            if (!connectionsPerUser.TryGetValue(userId, out var current))
                return false;

            if (current <= 1)
            {
                // Compare-and-remove so a reconnect landing between the read and the
                // remove is not silently discarded.
                if (((ICollection<KeyValuePair<Guid, int>>)connectionsPerUser)
                    .Remove(new KeyValuePair<Guid, int>(userId, current)))
                    return true;
            }
            else if (connectionsPerUser.TryUpdate(userId, current - 1, current))
            {
                return false;
            }
        }
    }
}
