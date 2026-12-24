namespace TripleBackend.Models;

/// <summary>
/// One way into an account: Google, Facebook, the editor's dev sign-in, and whatever is added
/// later. The pair (<see cref="Provider"/>, <see cref="Subject"/>) is the provider's own stable
/// id for the person and is unique; an account can have one row per provider.
///
/// Accounts are joined by e-mail, the user's rule: a Google and a Facebook sign-in with the
/// same address are the same player. That join happens only for an address the provider has
/// verified -- see UserService.SignInAsync -- because an unverified address is anybody's to
/// type in.
/// </summary>
public class UserLogin
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    /// <summary>"google", "facebook", "dev" -- see <see cref="Services.LoginProviders"/>.</summary>
    public required string Provider { get; set; }

    /// <summary>The provider's id for the person: Google's "sub", Facebook's app-scoped user id.</summary>
    public required string Subject { get; set; }

    /// <summary>The address the provider gave on the last sign-in, for the record. Not the key.</summary>
    public string? Email { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }
}

/// <summary>
/// A profile picture the server keeps itself, because the provider's address for it does not
/// last: Facebook's picture links expire within days, and a player signs in with Facebook once
/// and then lives on refresh tokens. So the picture is copied at sign-in and served from here,
/// under <see cref="Token"/> -- random, so the address says nothing about whose account it is.
/// Google's addresses are stable and are used as they are.
/// </summary>
public class UserPicture
{
    public Guid UserId { get; set; }

    public required string Token { get; set; }

    public required string ContentType { get; set; }

    public required byte[] Data { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
