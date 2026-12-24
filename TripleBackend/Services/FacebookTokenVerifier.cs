using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace TripleBackend.Services;

public sealed class FacebookOptions
{
    public const string SectionName = "Facebook";

    /// <summary>The Facebook app's id. Public; it is in the client too.</summary>
    public string AppId { get; set; } = "";

    /// <summary>The app secret. Never in appsettings: /etc/triplecard/*.env, Facebook__AppSecret.</summary>
    public string AppSecret { get; set; } = "";

    public bool Configured => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(AppSecret);
}

public interface IFacebookTokenVerifier
{
    /// <summary>
    /// Who a Facebook access token belongs to, with their picture copied, or null when the token
    /// is not valid for our app.
    /// </summary>
    Task<ExternalIdentity?> VerifyAsync(string accessToken, CancellationToken ct);
}

/// <summary>
/// Checks a Facebook Login access token with Facebook itself. There is no signature to check
/// locally, as there is with Google's ID token: an access token is opaque, and the only way to
/// know it is real, and was issued to our app and not to another one, is to ask.
///
/// Three calls, all to graph.facebook.com:
/// - debug_token, with the app's own token, says whether the user token is valid and for which
///   app. The app check is the one that matters: a token issued to some other app would pass
///   everything else and let anyone who has one sign in as its owner here.
/// - /me gives the id, the name and the address -- the address only if the person has a
///   confirmed one and allowed it, which is why it may be missing.
/// - /me/picture gives a link to the picture, and the picture is downloaded here and now,
///   because that link stops working within days (see UserPicture).
///
/// Every call after the first carries appsecret_proof, so a token that leaks from the device is
/// not enough on its own to call the Graph API as our app.
/// </summary>
public sealed class FacebookTokenVerifier(
    HttpClient http,
    IOptions<FacebookOptions> options,
    ILogger<FacebookTokenVerifier> logger) : IFacebookTokenVerifier
{
    private const string Graph = "https://graph.facebook.com/v21.0";

    //A profile picture, not a photo album: anything bigger than this is not what we asked for.
    private const int MaxPictureBytes = 2 * 1024 * 1024;

    private readonly FacebookOptions _options = options.Value;

    public async Task<ExternalIdentity?> VerifyAsync(string accessToken, CancellationToken ct)
    {
        if (!_options.Configured)
        {
            logger.LogWarning("Facebook sign-in attempted but Facebook:AppId/AppSecret are not configured");
            return null;
        }

        if (string.IsNullOrWhiteSpace(accessToken)) return null;

        try
        {
            string appToken = _options.AppId + "|" + _options.AppSecret;

            var debug = await http.GetFromJsonAsync<JsonElement>(
                "https://graph.facebook.com/debug_token?input_token=" + Uri.EscapeDataString(accessToken)
                + "&access_token=" + Uri.EscapeDataString(appToken), ct);

            var data = debug.GetProperty("data");
            bool valid = data.TryGetProperty("is_valid", out var v) && v.GetBoolean();
            string? appId = data.TryGetProperty("app_id", out var a) ? a.GetString() : null;
            string? userId = data.TryGetProperty("user_id", out var u) ? u.GetString() : null;

            if (!valid || appId != _options.AppId || string.IsNullOrEmpty(userId))
            {
                logger.LogWarning("Rejected Facebook token: valid={Valid} app={App}", valid, appId);
                return null;
            }

            string proof = AppSecretProof(accessToken);
            string auth = "access_token=" + Uri.EscapeDataString(accessToken) + "&appsecret_proof=" + proof;

            var me = await http.GetFromJsonAsync<JsonElement>(Graph + "/me?fields=id,name,email&" + auth, ct);

            string id = me.GetProperty("id").GetString() ?? "";
            if (id != userId)
            {
                logger.LogWarning("Rejected Facebook token: /me id does not match debug_token");
                return null;
            }

            string? name = me.TryGetProperty("name", out var n) ? n.GetString() : null;
            string? email = me.TryGetProperty("email", out var e) ? e.GetString() : null;

            var picture = await DownloadPictureAsync(auth, ct);

            // Facebook returns an address only when it is a confirmed one, so it is taken as
            // verified. Without one the account is opened on its own, the user's choice.
            return new ExternalIdentity(LoginProviders.Facebook, id, email,
                EmailVerified: !string.IsNullOrWhiteSpace(email), name, Picture: picture);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException
                                   or InvalidOperationException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Facebook token check failed");
            return null;
        }
    }

    /// <summary>
    /// The picture's bytes, or null for none -- including Facebook's grey silhouette, which is
    /// "no picture" dressed as one; the client draws the initial for that instead. A failure here
    /// costs the picture, not the sign-in.
    /// </summary>
    private async Task<PictureData?> DownloadPictureAsync(string auth, CancellationToken ct)
    {
        try
        {
            var info = await http.GetFromJsonAsync<JsonElement>(
                Graph + "/me/picture?type=large&width=400&height=400&redirect=false&" + auth, ct);

            var data = info.GetProperty("data");
            if (data.TryGetProperty("is_silhouette", out var s) && s.GetBoolean()) return null;

            string? url = data.TryGetProperty("url", out var u) ? u.GetString() : null;
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://")) return null;

            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return null;

            string type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (!type.StartsWith("image/")) return null;

            if (response.Content.Headers.ContentLength > MaxPictureBytes) return null;

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return bytes.Length is > 0 and <= MaxPictureBytes ? new PictureData(bytes, type) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException
                                   or TaskCanceledException)
        {
            logger.LogInformation(ex, "Facebook picture could not be copied");
            return null;
        }
    }

    private string AppSecretProof(string accessToken)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_options.AppSecret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(accessToken))).ToLowerInvariant();
    }
}
