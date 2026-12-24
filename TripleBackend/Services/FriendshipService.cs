using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

public enum FriendRequestOutcome
{
    Sent,

    /// <summary>The other player had already asked, so asking back accepts it.</summary>
    Accepted,

    AlreadyFriends,
    AlreadyPending,

    /// <summary>
    /// This player has blocked the other one. Friendship with someone you have blocked would
    /// be two opposite decisions standing at once, so the block has to be lifted first.
    /// </summary>
    Blocked,

    /// <summary>
    /// The other player has blocked this one. Kept apart from <see cref="Blocked"/> because the
    /// two are answered differently: the one who was blocked is never told, so the callers
    /// answer this as if the request went out, and send the blocker nothing.
    /// </summary>
    BlockedByThem,

    /// <summary>No such username.</summary>
    NoSuchPlayer,

    /// <summary>A player cannot befriend themselves.</summary>
    Self
}

/// <summary>One entry in a friend list. The name is already arranged for drawing.</summary>
public sealed record FriendDto(
    Guid FriendshipId, Guid UserId, string Username, int Rating, bool Online, string Status);

/// <summary>
/// <paramref name="Incoming"/> is what the player can act on; <paramref name="Outgoing"/> is
/// what they are waiting for. Kept apart because only one of them has buttons.
/// </summary>
public sealed record FriendListDto(FriendDto[] Friends, FriendDto[] Incoming, FriendDto[] Outgoing);

/// <summary>
/// Where one player stands with another, from the asking player's side: "none", "outgoing"
/// (they asked), "incoming" (they were asked), "friends", "blocked", or "self".
///
/// <paramref name="FriendshipId"/> is the row to act on, and it is null unless there is
/// something the asking player may do with it. A blocked row is deliberately not named: either
/// side may delete a friendship row, so handing the blocked requester its id would let them
/// clear the block and ask again.
/// </summary>
public sealed record FriendRelationDto(string State, Guid? FriendshipId);

public interface IFriendshipService
{
    /// <summary>
    /// Asks by name. The addressee's id comes back with the outcome so the caller can push a
    /// notification at them -- it is the only place that resolves the name, and looking it up
    /// a second time would be a second chance to resolve it differently.
    /// </summary>
    Task<(FriendRequestOutcome Outcome, Guid? AddresseeId)> RequestByUsernameAsync(
        Guid requesterId, string? username, CancellationToken ct);
    Task<FriendRequestOutcome> RequestAsync(Guid requesterId, Guid addresseeId, CancellationToken ct);
    /// <summary>The other side's id, or null if there was nothing to accept.</summary>
    Task<Guid?> AcceptAsync(Guid userId, Guid friendshipId, CancellationToken ct);

    /// <summary>The other side's id, or null if there was nothing to remove.</summary>
    Task<Guid?> RemoveAsync(Guid userId, Guid friendshipId, CancellationToken ct);
    Task<FriendListDto> ListAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Where the two stand with each other. Read from the same row the rest of this service
    /// reads, so a screen never has to keep its own idea of the friendship and watch it go
    /// stale while the other side answers.
    /// </summary>
    Task<FriendRelationDto> RelationAsync(Guid userId, Guid otherId, CancellationToken ct);
    Task<bool> AreFriendsAsync(Guid a, Guid b, CancellationToken ct);

    /// <summary>
    /// The accounts this player is actually friends with, ids and nothing else. Its caller is
    /// the presence broadcast, which needs an audience rather than a list: names, ratings and
    /// pending requests would all be fetched only to be dropped, and this runs on every connect
    /// and every disconnect.
    /// </summary>
    Task<Guid[]> AcceptedFriendIdsAsync(Guid userId, CancellationToken ct);
}

/// <summary>
/// Friendships, one row per pair. Direction is kept because it decides who may accept, but a
/// pair can only ever have one row: the reverse direction is looked for before a request is
/// made, and finding it accepts rather than creating a second.
/// </summary>
public sealed class FriendshipService(AppDbContext db, IOnlineTracker online) : IFriendshipService
{
    public async Task<(FriendRequestOutcome Outcome, Guid? AddresseeId)> RequestByUsernameAsync(
        Guid requesterId, string? username, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username)) return (FriendRequestOutcome.NoSuchPlayer, null);

        // Folded the same way the name was stored, so it can be found however it was typed.
        string normalized = Usernames.Fold(username);

        var target = await db.Users
            .Where(u => u.UsernameNormalized == normalized)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);

        if (target == Guid.Empty) return (FriendRequestOutcome.NoSuchPlayer, null);

        return (await RequestAsync(requesterId, target, ct), target);
    }

    public async Task<FriendRequestOutcome> RequestAsync(Guid requesterId, Guid addresseeId, CancellationToken ct)
    {
        if (requesterId == addresseeId) return FriendRequestOutcome.Self;

        // A block outranks any friendship row, in both directions. It was not asked at all until
        // the in-match menu was seen offering "add friend" to someone the player had blocked --
        // the Blocks table and this service had never been introduced. Asked before the row,
        // because a pending request from before the block must not be the way round it.
        var blockers = await db.Blocks
            .Where(b => (b.BlockerId == requesterId && b.BlockedId == addresseeId) ||
                        (b.BlockerId == addresseeId && b.BlockedId == requesterId))
            .Select(b => b.BlockerId)
            .ToListAsync(ct);

        if (blockers.Contains(requesterId)) return FriendRequestOutcome.Blocked;
        if (blockers.Count > 0) return FriendRequestOutcome.BlockedByThem;

        var existing = await db.Friendships
            .FirstOrDefaultAsync(f =>
                (f.RequesterId == requesterId && f.AddresseeId == addresseeId) ||
                (f.RequesterId == addresseeId && f.AddresseeId == requesterId), ct);

        if (existing is not null)
        {
            if (existing.Status == FriendshipStatus.Accepted) return FriendRequestOutcome.AlreadyFriends;

            if (existing.Status == FriendshipStatus.Blocked) return FriendRequestOutcome.Blocked;

            // They asked first and this is the answer to it. Treating "ask back" as acceptance
            // saves a player from having to find a pending request they were already answering.
            if (existing.AddresseeId == requesterId)
            {
                existing.Status = FriendshipStatus.Accepted;
                existing.RespondedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);

                return FriendRequestOutcome.Accepted;
            }

            return FriendRequestOutcome.AlreadyPending;
        }

        db.Friendships.Add(new Friendship
        {
            Id = Guid.CreateVersion7(),
            RequesterId = requesterId,
            AddresseeId = addresseeId,
            Status = FriendshipStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Both sides asking in the same instant. One row wins; the other request is not an
            // error, it is the same friendship.
            return FriendRequestOutcome.AlreadyPending;
        }

        return FriendRequestOutcome.Sent;
    }

    /// <summary>Only the side that was asked can accept — otherwise asking would be accepting.</summary>
    public async Task<Guid?> AcceptAsync(Guid userId, Guid friendshipId, CancellationToken ct)
    {
        var friendship = await db.Friendships
            .FirstOrDefaultAsync(f => f.Id == friendshipId && f.AddresseeId == userId, ct);

        if (friendship is null || friendship.Status != FriendshipStatus.Pending) return null;

        // Blocking removes the pending rows between the two, but a row can still be read by a
        // screen drawn before the block. Accepting it must not be the way round one.
        bool blocked = await db.Blocks.AnyAsync(b =>
            (b.BlockerId == userId && b.BlockedId == friendship.RequesterId) ||
            (b.BlockerId == friendship.RequesterId && b.BlockedId == userId), ct);

        if (blocked) return null;

        friendship.Status = FriendshipStatus.Accepted;
        friendship.RespondedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return friendship.RequesterId;
    }

    /// <summary>
    /// Removes a friendship or declines a request — the same action from the row's point of
    /// view, and either side may do it.
    /// </summary>
    public async Task<Guid?> RemoveAsync(Guid userId, Guid friendshipId, CancellationToken ct)
    {
        var friendship = await db.Friendships
            .FirstOrDefaultAsync(f => f.Id == friendshipId &&
                (f.RequesterId == userId || f.AddresseeId == userId), ct);

        if (friendship is null) return null;

        db.Friendships.Remove(friendship);
        await db.SaveChangesAsync(ct);

        // The user's rule: when two people stop being friends, what they wrote to each other
        // goes too. Messages can only pass between friends, so there is nothing to keep it for.
        // Here rather than in the controller so every way a friendship ends takes it along.
        await db.DirectMessages
            .Where(m => (m.SenderId == friendship.RequesterId && m.RecipientId == friendship.AddresseeId)
                     || (m.SenderId == friendship.AddresseeId && m.RecipientId == friendship.RequesterId))
            .ExecuteDeleteAsync(ct);

        return friendship.RequesterId == userId ? friendship.AddresseeId : friendship.RequesterId;
    }

    public async Task<FriendListDto> ListAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.Friendships
            .Where(f => (f.RequesterId == userId || f.AddresseeId == userId)
                        && f.Status != FriendshipStatus.Blocked)
            .Select(f => new
            {
                f.Id,
                f.Status,
                f.RequesterId,
                Other = f.RequesterId == userId ? f.Addressee! : f.Requester!
            })
            .ToListAsync(ct);

        var friends = new List<FriendDto>();
        var incoming = new List<FriendDto>();
        var outgoing = new List<FriendDto>();

        foreach (var row in rows)
        {
            var dto = new FriendDto(
                row.Id,
                row.Other.Id,
                DisplayNames.ForDisplay(row.Other.Username ?? ""),
                (int)Math.Round(row.Other.Rating),
                online.IsOnline(row.Other.Id),
                row.Status.ToString().ToLowerInvariant());

            if (row.Status == FriendshipStatus.Accepted) friends.Add(dto);
            else if (row.RequesterId == userId) outgoing.Add(dto);
            else incoming.Add(dto);
        }

        // Online friends first: the list exists mainly to find someone to play right now.
        return new FriendListDto(
            friends.OrderByDescending(f => f.Online).ThenBy(f => f.Username).ToArray(),
            incoming.ToArray(),
            outgoing.ToArray());
    }

    public async Task<FriendRelationDto> RelationAsync(Guid userId, Guid otherId, CancellationToken ct)
    {
        if (userId == otherId) return new FriendRelationDto("self", null);

        // One row covers the pair whichever way it was asked, so both directions are looked for
        // and the direction is read off the row rather than the query.
        var row = await db.Friendships
            .Where(f => (f.RequesterId == userId && f.AddresseeId == otherId) ||
                        (f.RequesterId == otherId && f.AddresseeId == userId))
            .Select(f => new { f.Id, f.Status, f.RequesterId })
            .FirstOrDefaultAsync(ct);

        if (row is null) return new FriendRelationDto("none", null);

        if (row.Status == FriendshipStatus.Blocked) return new FriendRelationDto("blocked", null);

        string state = row.Status == FriendshipStatus.Accepted
            ? "friends"
            : row.RequesterId == userId ? "outgoing" : "incoming";

        return new FriendRelationDto(state, row.Id);
    }

    public Task<bool> AreFriendsAsync(Guid a, Guid b, CancellationToken ct) =>
        db.Friendships.AnyAsync(f => f.Status == FriendshipStatus.Accepted &&
            ((f.RequesterId == a && f.AddresseeId == b) ||
             (f.RequesterId == b && f.AddresseeId == a)), ct);

    public Task<Guid[]> AcceptedFriendIdsAsync(Guid userId, CancellationToken ct) =>
        db.Friendships
            .Where(f => f.Status == FriendshipStatus.Accepted &&
                        (f.RequesterId == userId || f.AddresseeId == userId))
            // Accepted only, so a pending request is not an audience: somebody who has been
            // asked and has not answered should not be told when the asker opens the game.
            .Select(f => f.RequesterId == userId ? f.AddresseeId : f.RequesterId)
            .ToArrayAsync(ct);
}
