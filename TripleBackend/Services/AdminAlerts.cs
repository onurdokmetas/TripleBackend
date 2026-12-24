using System.Collections.Concurrent;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TripleBackend.Data;
using TripleBackend.Options;

namespace TripleBackend.Services;

public interface IAdminAlerts
{
    /// <summary>A signed-in player's first connection. Returns at once; the send goes on alone.</summary>
    void PlayerOnline(Guid userId);

    /// <summary>A player who joined the queue and was not paired on the spot.</summary>
    void PlayerQueued(Guid userId, string? username);
}

/// <summary>
/// Tells the admin's phone that somebody is playing (see <see cref="AdminAlertOptions"/>).
///
/// Nothing is said about the admin's own account, nor while the admin has the game open: they
/// can see the count, and the alert is for when they cannot. A failed send is logged and
/// forgotten -- the player it was about must never wait on it.
/// </summary>
public sealed class AdminAlerts(
    IOptions<AdminAlertOptions> options,
    IOptions<AdminOptions> admin,
    IOnlineTracker onlineTracker,
    IServiceScopeFactory scopes,
    IHttpClientFactory httpFactory,
    ILogger<AdminAlerts> logger) : IAdminAlerts
{
    public const string HttpClientName = "ntfy";

    private readonly AlertThrottle throttle = new(
        TimeSpan.FromMinutes(options.Value.OnlineQuietMinutes),
        TimeSpan.FromMinutes(options.Value.QueueQuietMinutes));

    public void PlayerOnline(Guid userId) => Fire(userId, null, queued: false);

    public void PlayerQueued(Guid userId, string? username) => Fire(userId, username, queued: true);

    private void Fire(Guid userId, string? username, bool queued)
    {
        if (string.IsNullOrWhiteSpace(options.Value.NtfyUrl)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await SendAsync(userId, username, queued);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Admin alert for {UserId} failed", userId);
            }
        });
    }

    private async Task SendAsync(Guid userId, string? username, bool queued)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // The normalized address, for the reason OnlineController gives.
        var adminEmails = admin.Value.Emails.Select(Emails.Normalize).OfType<string>().ToList();
        var adminIds = await db.Users
            .Where(u => u.EmailNormalized != null && adminEmails.Contains(u.EmailNormalized))
            .Select(u => u.Id)
            .ToListAsync();

        if (adminIds.Contains(userId) || adminIds.Any(onlineTracker.IsOnline)) return;

        if (!throttle.ShouldSend(userId, queued, DateTimeOffset.UtcNow)) return;

        username ??= await db.Users.Where(u => u.Id == userId).Select(u => u.Username).SingleOrDefaultAsync();

        string text = AlertText(username, queued);

        using var request = new HttpRequestMessage(HttpMethod.Post, options.Value.NtfyUrl)
        {
            Content = new StringContent(text, Encoding.UTF8, "text/plain")
        };
        request.Headers.Add("Title", "Triple");

        // Someone waiting is the one worth getting up for: it rings even when the phone is set
        // to show ordinary notifications quietly.
        if (queued) request.Headers.Add("Priority", "high");

        var client = httpFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request);

        logger.LogInformation("Admin alert ({Kind}) for {UserId}: {Status}",
            queued ? "queued" : "online", userId, (int)response.StatusCode);
    }

    public static string AlertText(string? username, bool queued)
    {
        string name = string.IsNullOrWhiteSpace(username) ? "Adı olmayan bir oyuncu" : username;
        return queued ? name + " sırada bekliyor" : name + " oyunu açtı";
    }
}

/// <summary>
/// At most one alert of each kind per player in its quiet time. Kept in memory: a restart that
/// forgets it costs at most one extra alert per player.
/// </summary>
public sealed class AlertThrottle(TimeSpan onlineQuiet, TimeSpan queueQuiet)
{
    private readonly ConcurrentDictionary<(Guid UserId, bool Queued), DateTimeOffset> lastSent = new();

    public bool ShouldSend(Guid userId, bool queued, DateTimeOffset now)
    {
        var key = (userId, queued);
        var quiet = queued ? queueQuiet : onlineQuiet;

        while (true)
        {
            if (!lastSent.TryGetValue(key, out var previous))
            {
                if (lastSent.TryAdd(key, now)) return true;
                continue;
            }

            if (now - previous < quiet) return false;
            if (lastSent.TryUpdate(key, now, previous)) return true;
        }
    }
}
