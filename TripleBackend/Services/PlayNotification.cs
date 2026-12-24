using System.Text;
using System.Text.Json;

namespace TripleBackend.Services;

public enum PlayNotificationKind
{
    /// <summary>Something about a subscription changed: renewed, cancelled, expired, on hold...</summary>
    Subscription,
    /// <summary>A purchase was refunded or charged back. Only subscriptions are acted on.</summary>
    Voided,
    /// <summary>Sent from Play Console's "send test notification" button.</summary>
    Test,
    /// <summary>A one-time product, or a kind this server does not know. The game sells none.</summary>
    Other
}

/// <summary>
/// One real-time developer notification, out of the Pub/Sub push message that carries it. Only
/// what the server acts on is kept: whose app, what kind, and the token to ask Google about. The
/// notification type number is kept for the log; the state itself is always asked of Google.
/// </summary>
public sealed record PlayNotification(string PackageName, PlayNotificationKind Kind, string? PurchaseToken, int? Type)
{
    /// <summary>
    /// The push body is <c>{"message":{"data":"&lt;base64 JSON&gt;","messageId":...},"subscription":...}</c>.
    /// Null for anything that is not shaped like one, which the caller drops.
    /// </summary>
    public static PlayNotification? FromPushBody(string body)
    {
        try
        {
            using var push = JsonDocument.Parse(body);

            if (!push.RootElement.TryGetProperty("message", out var message)
                || !message.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.String)
                return null;

            var json = Encoding.UTF8.GetString(Convert.FromBase64String(data.GetString()!));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var package = root.TryGetProperty("packageName", out var p) ? p.GetString() ?? "" : "";

            if (root.TryGetProperty("subscriptionNotification", out var sub))
                return new PlayNotification(package, PlayNotificationKind.Subscription,
                    String(sub, "purchaseToken"), Int(sub, "notificationType"));

            if (root.TryGetProperty("voidedPurchaseNotification", out var voided))
            {
                // productType 1 is a subscription, 2 a one-time product.
                var kind = Int(voided, "productType") == 1 ? PlayNotificationKind.Voided : PlayNotificationKind.Other;
                return new PlayNotification(package, kind, String(voided, "purchaseToken"), Int(voided, "refundType"));
            }

            if (root.TryGetProperty("testNotification", out _))
                return new PlayNotification(package, PlayNotificationKind.Test, null, null);

            return new PlayNotification(package, PlayNotificationKind.Other, null, null);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // Google writes these as numbers; read a string too, in case.
    private static int? Int(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out n)) return n;
        return null;
    }
}
