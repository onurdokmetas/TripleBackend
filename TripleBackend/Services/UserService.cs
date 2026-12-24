using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TripleBackend.Data;
using TripleBackend.Models;
using TripleBackend.Options;

namespace TripleBackend.Services;

/// <summary>
/// What came of trying to claim a name. <paramref name="Error"/> is meaningful only when it
/// failed validation; <paramref name="Taken"/> is the one failure the rules cannot predict,
/// because it depends on everyone else.
/// </summary>
public readonly record struct SetUsernameResult(bool Ok, bool Taken, UsernameError Error, string? Username);

public interface IUserService
{
    Task<User> UpsertFromGoogleAsync(GoogleIdentity identity, CancellationToken ct);

    /// <summary>
    /// Signs in with any provider: finds the account by this provider's id, or by a verified
    /// address another way in already has, or opens one. See the body for the order.
    /// </summary>
    Task<User> SignInAsync(ExternalIdentity identity, CancellationToken ct);

    /// <summary>True when the last sign-in joined a new way in to an existing account.</summary>
    bool LastSignInLinked { get; }

    /// <summary>
    /// Deletes the account and everything that belongs to it. False when there was no account.
    /// See the body for what is kept.
    /// </summary>
    Task<bool> DeleteAccountAsync(Guid userId, CancellationToken ct);

    /// <summary>Claims a name for this account, or says why it could not be claimed.</summary>
    Task<SetUsernameResult> SetUsernameAsync(Guid userId, string? raw, CancellationToken ct);

    /// <summary>The player's own name, null until they pick one.</summary>
    Task<string?> GetUsernameAsync(Guid userId, CancellationToken ct);

    /// <summary>The account behind a name, however it was typed; null if there is none.</summary>
    Task<Guid?> FindIdByUsernameAsync(string? username, CancellationToken ct);

    /// <summary>The chat setting on the account, "on" if the account does not exist.</summary>
    Task<string> GetChatModeAsync(Guid userId, CancellationToken ct);

    /// <summary>Series this account has finished, zero if the account does not exist.</summary>
    Task<int> GetSeriesPlayedAsync(Guid userId, CancellationToken ct);

    /// <summary>Stores the chat setting. False for a value that is not one of ChatModes.</summary>
    Task<bool> SetChatModeAsync(Guid userId, string? mode, CancellationToken ct);

    /// <summary>
    /// Stores the country, already chosen by the caller; null leaves the stored one alone, so a
    /// device that could not tell this time does not wipe what an earlier one knew.
    /// </summary>
    Task SetCountryAsync(Guid userId, string? country, CancellationToken ct);

    /// <summary>What another player sees of this one besides the name: picture and country.</summary>
    Task<PublicLook> GetLookAsync(Guid userId, CancellationToken ct);
}

/// <summary>
/// Google's picture address as Google gave it (the client asks for the size it draws at) and the
/// two-letter country. Either may be null.
/// </summary>
public readonly record struct PublicLook(string? Picture, string? Country);

public sealed class UserService(AppDbContext db) : IUserService
{
    public Task<User> UpsertFromGoogleAsync(GoogleIdentity identity, CancellationToken ct) =>
        // GoogleTokenVerifier refuses a token whose address Google has not verified, so an
        // identity that gets this far always has one.
        SignInAsync(new ExternalIdentity(LoginProviders.Google, identity.Subject, identity.Email,
            EmailVerified: true, identity.Name, PictureUrl: identity.Picture), ct);

    public async Task<User> SignInAsync(ExternalIdentity identity, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        string? normalized = identity.EmailVerified ? Emails.Normalize(identity.Email) : null;

        // 1. This way in has been used before: it names the account, whatever the address says
        //    now. Addresses change; the provider's id for the person does not.
        var login = await db.UserLogins
            .FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.Subject == identity.Subject, ct);

        User? user = login is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == login.UserId, ct);

        // Accounts from before UserLogin existed are found by Google's id on the account itself.
        // The migration gave every one of them a row, so this is only a safety net.
        if (user is null && identity.Provider == LoginProviders.Google)
            user = await db.Users.FirstOrDefaultAsync(u => u.GoogleSubject == identity.Subject, ct);

        // 2. A new way in with a verified address that an account already has: the same person,
        //    the user's rule -- a Facebook sign-in with the address of a Google account is that
        //    Google account. Only ever for a verified address; see LoginProviders.Dev.
        bool linked = false;
        if (user is null && normalized is not null)
        {
            user = await db.Users.FirstOrDefaultAsync(u => u.EmailNormalized == normalized, ct);
            linked = user is not null;
        }

        // 3. Nobody: a new account.
        if (user is null)
        {
            user = new User
            {
                Id = Guid.CreateVersion7(),
                Email = identity.Email,
                EmailNormalized = normalized,
                CreatedAt = now
            };
            db.Users.Add(user);
        }

        if (login is null)
        {
            db.UserLogins.Add(new UserLogin
            {
                Id = Guid.CreateVersion7(),
                UserId = user.Id,
                Provider = identity.Provider,
                Subject = identity.Subject,
                Email = identity.Email,
                CreatedAt = now,
                LastUsedAt = now
            });
        }
        else
        {
            login.Email = identity.Email;
            login.LastUsedAt = now;
        }

        if (identity.Provider == LoginProviders.Google) user.GoogleSubject = identity.Subject;

        // An account that had no verified address -- opened by a provider that gave none -- takes
        // the first one it is given, unless another account already holds it. Two existing
        // accounts are never merged here: that would move one player's games onto another's.
        if (user.EmailNormalized is null && normalized is not null
            && !await db.Users.AnyAsync(u => u.EmailNormalized == normalized && u.Id != user.Id, ct))
        {
            user.Email = identity.Email;
            user.EmailNormalized = normalized;
        }

        if (!string.IsNullOrWhiteSpace(identity.Name)) user.DisplayName = identity.Name;

        // The picture follows the way in last used -- the user's rule: signing in with Facebook
        // shows the Facebook picture.
        if (identity.Picture is not null)
            user.PictureUrl = await StorePictureAsync(user.Id, identity.Picture, now, ct);
        else if (!string.IsNullOrWhiteSpace(identity.PictureUrl))
            user.PictureUrl = identity.PictureUrl;

        user.LastSeenAt = now;

        await db.SaveChangesAsync(ct);

        LastSignInLinked = linked;
        return user;
    }

    /// <summary>
    /// Set when the last <see cref="SignInAsync"/> joined a new way in to an existing account by
    /// its address. For the log line; the service is scoped to one request.
    /// </summary>
    public bool LastSignInLinked { get; private set; }

    /// <summary>
    /// Keeps the picture and returns the address it is served from. Relative on purpose: the
    /// same row serves the test server and the live one, and the client knows which it talks to.
    /// The token stays with the account; the version changes, so a new picture is not hidden
    /// behind a cached old one.
    /// </summary>
    private async Task<string> StorePictureAsync(Guid userId, PictureData picture, DateTimeOffset now, CancellationToken ct)
    {
        var row = await db.UserPictures.FirstOrDefaultAsync(p => p.UserId == userId, ct);

        if (row is null)
        {
            row = new UserPicture
            {
                UserId = userId,
                Token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
                ContentType = picture.ContentType,
                Data = picture.Data,
                UpdatedAt = now
            };
            db.UserPictures.Add(row);
        }
        else
        {
            row.ContentType = picture.ContentType;
            row.Data = picture.Data;
            row.UpdatedAt = now;
        }

        return "/api/pictures/" + row.Token + "?v=" + now.ToUnixTimeSeconds();
    }

    public async Task<SetUsernameResult> SetUsernameAsync(Guid userId, string? raw, CancellationToken ct)
    {
        var check = Usernames.Check(raw);
        if (!check.Ok) return new SetUsernameResult(false, false, check.Error, null);

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return new SetUsernameResult(false, false, UsernameError.None, null);

        // Keeping the same name is not a clash with itself, and re-sending the current one
        // should not fail — a client retrying a request it never saw the answer to is normal.
        if (user.UsernameNormalized == check.Normalized)
        {
            user.Username = check.Username;
            await db.SaveChangesAsync(ct);
            return new SetUsernameResult(true, false, UsernameError.None, check.Username);
        }

        bool taken = await db.Users
            .AnyAsync(u => u.UsernameNormalized == check.Normalized && u.Id != userId, ct);

        if (taken) return new SetUsernameResult(false, true, UsernameError.None, null);

        user.Username = check.Username;
        user.UsernameNormalized = check.Normalized;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two players can pass the check above at the same moment and only one row can
            // win the unique index. The loser is told the name is taken, which is what it is.
            return new SetUsernameResult(false, true, UsernameError.None, null);
        }

        return new SetUsernameResult(true, false, UsernameError.None, check.Username);
    }

    public async Task<bool> DeleteAccountAsync(Guid userId, CancellationToken ct)
    {
        // The series they played are kept, pointing at nobody, so the opponents' records still
        // add up -- the user's choice. Done first and explicitly: the database would do it too
        // (SetNull), but LeaverId has no foreign key and would be left holding the id.
        await db.MatchSeries.Where(s => s.PlayerAId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.PlayerAId, (Guid?)null), ct);
        await db.MatchSeries.Where(s => s.PlayerBId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.PlayerBId, (Guid?)null), ct);
        await db.MatchSeries.Where(s => s.LeaverId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LeaverId, (Guid?)null), ct);

        // Everything else goes with the row, by the database's own cascades: sign-in methods,
        // the stored picture, refresh tokens, friendships both ways, messages both ways, blocks
        // both ways, reports both ways, subscriptions.
        int deleted = await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(ct);
        return deleted > 0;
    }

    public async Task<string> GetChatModeAsync(Guid userId, CancellationToken ct) =>
        await db.Users.Where(u => u.Id == userId).Select(u => u.ChatMode).FirstOrDefaultAsync(ct)
        ?? ChatModes.On;

    public Task<int> GetSeriesPlayedAsync(Guid userId, CancellationToken ct) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.SeriesPlayed).FirstOrDefaultAsync(ct);

    public async Task<bool> SetChatModeAsync(Guid userId, string? mode, CancellationToken ct)
    {
        if (!ChatModes.IsValid(mode)) return false;

        await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.ChatMode, mode!), ct);

        return true;
    }

    public async Task SetCountryAsync(Guid userId, string? country, CancellationToken ct)
    {
        if (country is null) return;

        await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.CountryCode, country), ct);
    }

    public async Task<PublicLook> GetLookAsync(Guid userId, CancellationToken ct) =>
        await db.Users.Where(u => u.Id == userId)
            .Select(u => new PublicLook(u.PictureUrl, u.CountryCode))
            .FirstOrDefaultAsync(ct);

    public Task<string?> GetUsernameAsync(Guid userId, CancellationToken ct) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.Username).FirstOrDefaultAsync(ct);

    public async Task<Guid?> FindIdByUsernameAsync(string? username, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username)) return null;

        // Folded the same way the name was stored, so it is found however it was typed.
        string normalized = Usernames.Fold(username);

        var id = await db.Users.Where(u => u.UsernameNormalized == normalized)
                               .Select(u => u.Id)
                               .FirstOrDefaultAsync(ct);

        return id == Guid.Empty ? null : id;
    }
}
