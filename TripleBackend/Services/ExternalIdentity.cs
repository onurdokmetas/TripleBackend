namespace TripleBackend.Services;

/// <summary>The providers a player can sign in with. Stored in UserLogin.Provider.</summary>
public static class LoginProviders
{
    public const string Google = "google";
    public const string Facebook = "facebook";

    /// <summary>
    /// The editor's sign-in. Its address is whatever was typed into a request, so it is never
    /// treated as verified and never joins an account by e-mail.
    /// </summary>
    public const string Dev = "dev";
}

/// <summary>A picture's bytes, copied from a provider whose picture links do not last.</summary>
public sealed record PictureData(byte[] Data, string ContentType);

/// <summary>
/// Who a provider says is signing in. <paramref name="Subject"/> is the provider's own stable id;
/// <paramref name="Email"/> may be null (a Facebook account made with a phone number) and only
/// joins accounts when <paramref name="EmailVerified"/>.
///
/// The picture comes as one of two things: an address that lasts (<paramref name="PictureUrl"/>,
/// Google), or bytes the server keeps (<paramref name="Picture"/>, Facebook). Neither leaves the
/// account's picture as it was.
/// </summary>
public sealed record ExternalIdentity(
    string Provider,
    string Subject,
    string? Email,
    bool EmailVerified,
    string? Name,
    string? PictureUrl = null,
    PictureData? Picture = null);

public static class Emails
{
    /// <summary>The form accounts are joined by: trimmed and lower case. Null for no address.</summary>
    public static string? Normalize(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
}
