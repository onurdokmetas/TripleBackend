using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TripleBackend.Authorization;
using TripleBackend.Options;
using TripleBackend.Services;

namespace TripleBackend.Controllers;

/// <summary>
/// <paramref name="Username"/> is null until the player picks one, which is how the client
/// knows to put the name screen in front of them before anything else.
///
/// <paramref name="Ads"/> is how often ads are shown, and <paramref name="SeriesPlayed"/> how many
/// series this account has finished, which is what the new-player grace is counted in.
/// </summary>
public sealed record MeResponse(
    Guid UserId, EntitlementDto Entitlement, string? Username, string ChatMode,
    AdsSettingsDto Ads, int SeriesPlayed);

/// <summary>The five numbers of <see cref="AdsOptions"/>, as the client reads them.</summary>
public sealed record AdsSettingsDto(
    int MinSecondsBetweenAds, int SeriesPerAd, int LongSeriesSeconds, int NewPlayerFreeSeries,
    int IdleResetSeconds)
{
    public static AdsSettingsDto From(AdsOptions o) =>
        new(o.MinSecondsBetweenAds, o.SeriesPerAd, o.LongSeriesSeconds, o.NewPlayerFreeSeries,
            o.IdleResetSeconds);
}

/// <summary>"on", "friends" or "off" -- see ChatModes.</summary>
public sealed record SetChatModeRequest(string? Mode);

public sealed record SetUsernameRequest(string? Username);

/// <summary>The SIM's country as the phone reads it, lower case; null or empty with no SIM.</summary>
public sealed record SetCountryRequest(string? Sim);

/// <summary>What was stored, null if neither the SIM nor the address said.</summary>
public sealed record SetCountryResponse(string? Country);

/// <summary>
/// <paramref name="Error"/> is a short machine-readable reason the client turns into its own
/// wording: the message a player reads has to be in their language, and that lives in the game.
/// </summary>
public sealed record SetUsernameResponse(bool Ok, string? Username, string? Error);

[ApiController]
[Route("api/me")]
[Authorize]
public sealed class MeController(
    IEntitlementService entitlements,
    IPurchaseService purchases,
    IUserService users,
    IAddressCountry addressCountry,
    IMatchmakingService matchmaking,
    IMatchFlowService flow,
    IOptionsMonitor<AdsOptions> ads,
    ILogger<MeController> logger) : ControllerBase
{
    /// <summary>
    /// Who the caller is, whether they are a member and whether they have picked a name.
    /// Membership is reported so the client knows whether to show ads; it no longer decides
    /// what the player is allowed to do, so nothing here is a gate.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        //Renewals and cancellations are learnt by asking Google; this is where the answer is
        //needed, and it asks only about a subscription near its end that has not been checked
        //in the last hour.
        await purchases.RefreshStaleAsync(userId.Value, ct);

        var entitlement = await entitlements.GetAsync(userId.Value, ct);
        var username = await users.GetUsernameAsync(userId.Value, ct);
        var chatMode = await users.GetChatModeAsync(userId.Value, ct);
        var seriesPlayed = await users.GetSeriesPlayedAsync(userId.Value, ct);

        //A monitor rather than a snapshot, so an edited appsettings reaches the next launch of
        //every phone without a restart.
        return Ok(new MeResponse(
            userId.Value,
            EntitlementDto.From(entitlement),
            username,
            chatMode,
            AdsSettingsDto.From(ads.CurrentValue),
            seriesPlayed));
    }

    /// <summary>
    /// The chat setting from the settings screen. The device sends it when it changes and on
    /// every sign-in; the server needs it because a friend's message to this player is stored,
    /// and has to be refused while this player has chat off -- usually when they are not here.
    /// </summary>
    [HttpPut("chat-mode")]
    public async Task<IActionResult> SetChatMode([FromBody] SetChatModeRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        if (!await users.SetChatModeAsync(userId.Value, request.Mode, ct))
            return BadRequest(new ProblemDetails { Title = "Unknown chat mode" });

        return NoContent();
    }

    /// <summary>
    /// The country before the player's name. Sent by the device on every sign-in: the SIM if it
    /// has one, and otherwise the address this request came from. Every sign-in rather than once,
    /// because a new SIM is a new country and nothing else would ever say so.
    /// </summary>
    [HttpPut("country")]
    public async Task<IActionResult> SetCountry([FromBody] SetCountryRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        // The address is only looked up when it is needed; most phones have a SIM.
        string? country = Countries.Normalize(request.Sim)
                          ?? Countries.Normalize(addressCountry.Lookup(HttpContext.Connection.RemoteIpAddress));

        await users.SetCountryAsync(userId.Value, country, ct);

        return Ok(new SetCountryResponse(country));
    }

    /// <summary>
    /// Deletes the caller's account and its data, from the settings screen -- Google Play asks
    /// for this to be possible inside the app. A match being played is forfeited first, so the
    /// opponent is told the way any other exit tells them. 204 when done, 404 when there was no
    /// account left to delete.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> DeleteAccount(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is not null) await flow.ForfeitAsync(match, userId.Value);

        bool deleted = await users.DeleteAccountAsync(userId.Value, ct);

        logger.LogWarning("Account {UserId} deleted by its owner{Found}", userId.Value, deleted ? "" : " (not found)");

        return deleted ? NoContent() : NotFound();
    }

    /// <summary>
    /// Claims a name, or changes it. Deliberately not part of sign-in: the account exists the
    /// moment Google vouches for it, and the name is the player's own decision afterwards.
    /// </summary>
    [HttpPost("username")]
    public async Task<IActionResult> SetUsername([FromBody] SetUsernameRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized();

        var result = await users.SetUsernameAsync(userId.Value, request.Username, ct);

        if (result.Ok) return Ok(new SetUsernameResponse(true, result.Username, null));

        if (result.Taken) return Conflict(new SetUsernameResponse(false, null, "taken"));

        return BadRequest(new SetUsernameResponse(false, null, Wire(result.Error)));
    }

    private static string Wire(UsernameError error) => error switch
    {
        UsernameError.TooShort => "too_short",
        UsernameError.TooLong => "too_long",
        UsernameError.InvalidCharacter => "invalid_character",
        UsernameError.MixedScripts => "mixed_scripts",
        UsernameError.Reserved => "reserved",
        _ => "invalid"
    };
}
