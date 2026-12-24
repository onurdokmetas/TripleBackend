using System.Collections.Concurrent;

namespace TripleBackend.Services;

/// <summary>
/// Who has whose profile open, so the online word on it can follow the player it is about.
///
/// Friends already hear of each other's comings and goings (GameHub.BroadcastPresence); anyone
/// else's profile showed whatever was true when it was opened, and went on saying "online"
/// after the player had left. Reported by the user. The profile says whether someone is online
/// to whoever opens it, so telling the person looking at it that it changed gives nothing away
/// that opening it again would not.
///
/// One profile per watcher: a phone shows one screen. In memory, like the online tracker -- a
/// restart drops every connection, and every screen with them.
/// </summary>
public interface IProfileWatchers
{
    /// <summary>This player is now looking at that one's profile, instead of whatever they were.</summary>
    void Watch(Guid watcherId, Guid watchedId);

    /// <summary>This player is not looking at any profile.</summary>
    void Forget(Guid watcherId);

    /// <summary>Everyone looking at this player's profile.</summary>
    Guid[] WatchersOf(Guid watchedId);
}

public sealed class ProfileWatchers : IProfileWatchers
{
    private readonly ConcurrentDictionary<Guid, Guid> watching = new();

    public void Watch(Guid watcherId, Guid watchedId) => watching[watcherId] = watchedId;

    public void Forget(Guid watcherId) => watching.TryRemove(watcherId, out _);

    // A scan rather than a second index: it runs once per player coming or going, over the
    // players who have a profile open at that moment, which is a handful.
    public Guid[] WatchersOf(Guid watchedId) =>
        watching.Where(w => w.Value == watchedId).Select(w => w.Key).ToArray();
}
