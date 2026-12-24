using Microsoft.EntityFrameworkCore;
using TripleBackend.Data;
using TripleBackend.Models;

namespace TripleBackend.Services;

/// <summary>
/// One person on the blocked list.
///
/// The name and nothing else. A profile only names an account when there is a friendship, and
/// blocking is offered precisely where there is not one -- so the id stays on this side and
/// every endpoint here works by name, the way friend requests already do.
/// </summary>
public sealed record BlockedPlayerDto(string? Username);

/// <summary>What came of trying to block someone by name.</summary>
public enum BlockOutcome
{
    Blocked,

    /// <summary>No account by that name.</summary>
    NotFound,

    /// <summary>Blocking yourself.</summary>
    Self,

    /// <summary>They are a friend. The friendship comes off first, deliberately.</summary>
    Friends
}

public interface IBlockService
{
    /// <summary>
    /// Records the block. Idempotent: blocking someone already blocked is not an error, it is
    /// the same decision arriving twice, which is exactly what a retried tap looks like.
    ///
    /// Returns false only when there is nothing to record -- blocking yourself.
    /// </summary>
    Task<bool> BlockAsync(Guid blockerId, Guid blockedId, CancellationToken ct);

    /// <summary>Lifts one block. Only the person who made it can lift it.</summary>
    Task<bool> UnblockAsync(Guid blockerId, Guid blockedId, CancellationToken ct);

    /// <summary>Who this player has blocked, for the screen that lets them undo it.</summary>
    Task<BlockedPlayerDto[]> ListAsync(Guid blockerId, CancellationToken ct);

    /// <summary>Blocks by name, which is the only handle a profile of a non-friend carries.</summary>
    Task<BlockOutcome> BlockByUsernameAsync(Guid blockerId, string username, CancellationToken ct);

    /// <summary>Lifts a block by name. Silent about a name that was never blocked.</summary>
    Task UnblockByUsernameAsync(Guid blockerId, string username, CancellationToken ct);

    /// <summary>True when this player has blocked that one. One direction only.</summary>
    Task<bool> HasBlockedAsync(Guid blockerId, Guid blockedId, CancellationToken ct);

    /// <summary>
    /// True when either has blocked the other.
    ///
    /// Either direction, because the effects are not the blocker's alone: chat has two ends and
    /// a rematch has two players. The person who was blocked is never told, so their client
    /// cannot be the one keeping them apart -- the server has to answer for both.
    /// </summary>
    Task<bool> EitherBlockedAsync(Guid a, Guid b, CancellationToken ct);

    /// <summary>
    /// Everyone this player must be kept away from in the queue, in both directions.
    ///
    /// Read once when they join rather than asked per candidate: pairing runs inside
    /// MatchmakingService's lock, which is synchronous and holds the whole queue. A database
    /// round trip in there would stall every player waiting, so the answer travels with them.
    /// </summary>
    Task<HashSet<Guid>> AvoidSetAsync(Guid userId, CancellationToken ct);
}

public sealed class BlockService(AppDbContext db, ILogger<BlockService> logger) : IBlockService
{
    public async Task<bool> BlockAsync(Guid blockerId, Guid blockedId, CancellationToken ct)
    {
        if (blockerId == blockedId) return false;

        // A request still waiting between the two goes with the block, whichever way it was
        // asked. Left standing, it would sit in the blocker's list offering to accept the very
        // person they just refused -- and on the other side it would keep saying "(asked)".
        // Pending only: an accepted friendship is refused before anyone gets here.
        await db.Friendships
            .Where(f => f.Status == Models.FriendshipStatus.Pending &&
                        ((f.RequesterId == blockerId && f.AddresseeId == blockedId) ||
                         (f.RequesterId == blockedId && f.AddresseeId == blockerId)))
            .ExecuteDeleteAsync(ct);

        bool already = await db.Blocks
            .AnyAsync(b => b.BlockerId == blockerId && b.BlockedId == blockedId, ct);

        if (already) return true;

        db.Blocks.Add(new Block
        {
            Id = Guid.CreateVersion7(),
            BlockerId = blockerId,
            BlockedId = blockedId,
            CreatedAt = DateTimeOffset.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two taps landing together. The unique index is what settles it, and the loser of
            // that race wanted exactly what the winner just wrote.
            return true;
        }

        logger.LogInformation("Block added by {Blocker} on {Blocked}", blockerId, blockedId);
        return true;
    }

    public async Task<bool> UnblockAsync(Guid blockerId, Guid blockedId, CancellationToken ct)
    {
        int removed = await db.Blocks
            .Where(b => b.BlockerId == blockerId && b.BlockedId == blockedId)
            .ExecuteDeleteAsync(ct);

        if (removed > 0) logger.LogInformation("Block lifted by {Blocker} on {Blocked}", blockerId, blockedId);

        return removed > 0;
    }

    public Task<BlockedPlayerDto[]> ListAsync(Guid blockerId, CancellationToken ct) =>
        db.Blocks
          .Where(b => b.BlockerId == blockerId)
          .OrderByDescending(b => b.CreatedAt)
          .Select(b => new BlockedPlayerDto(b.Blocked!.Username))
          .ToArrayAsync(ct);

    public async Task<BlockOutcome> BlockByUsernameAsync(Guid blockerId, string username,
                                                        CancellationToken ct)
    {
        var target = await FindByUsernameAsync(username, ct);
        if (target is null) return BlockOutcome.NotFound;
        if (target.Value == blockerId) return BlockOutcome.Self;

        // The rule the player set: a friend is unfriended first, on purpose, so the two facts
        // never have to be true at once. Checked here as well as hidden in the client, because
        // a build already in someone's hands is beyond our reach.
        bool friends = await db.Friendships.AnyAsync(
            f => f.Status == Models.FriendshipStatus.Accepted
              && ((f.RequesterId == blockerId && f.AddresseeId == target.Value)
               || (f.RequesterId == target.Value && f.AddresseeId == blockerId)), ct);

        if (friends) return BlockOutcome.Friends;

        await BlockAsync(blockerId, target.Value, ct);
        return BlockOutcome.Blocked;
    }

    public async Task UnblockByUsernameAsync(Guid blockerId, string username, CancellationToken ct)
    {
        var target = await FindByUsernameAsync(username, ct);
        if (target is null) return;

        await UnblockAsync(blockerId, target.Value, ct);
    }

    /// <summary>
    /// The account behind a name. Case-insensitive, because a name typed or tapped from a list
    /// is the player's spelling of it rather than the stored one.
    /// </summary>
    private async Task<Guid?> FindByUsernameAsync(string username, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username)) return null;

        var name = username.Trim();

        var id = await db.Users
            .Where(u => u.Username != null && u.Username.ToLower() == name.ToLower())
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(ct);

        return id;
    }

    public Task<bool> HasBlockedAsync(Guid blockerId, Guid blockedId, CancellationToken ct) =>
        db.Blocks.AnyAsync(b => b.BlockerId == blockerId && b.BlockedId == blockedId, ct);

    public Task<bool> EitherBlockedAsync(Guid a, Guid b, CancellationToken ct) =>
        db.Blocks.AnyAsync(x => (x.BlockerId == a && x.BlockedId == b)
                             || (x.BlockerId == b && x.BlockedId == a), ct);

    public async Task<HashSet<Guid>> AvoidSetAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.Blocks
            .Where(b => b.BlockerId == userId || b.BlockedId == userId)
            .Select(b => new { b.BlockerId, b.BlockedId })
            .ToArrayAsync(ct);

        var set = new HashSet<Guid>();
        foreach (var row in rows)
            set.Add(row.BlockerId == userId ? row.BlockedId : row.BlockerId);

        return set;
    }
}
