using Google.Apis.AndroidPublisher.v3;
using Google.Apis.AndroidPublisher.v3.Data;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Microsoft.Extensions.Options;
using TripleBackend.Options;

namespace TripleBackend.Services;

/// <summary>
/// The two questions the server asks Google Play about a subscription, behind an interface so
/// the rules that act on the answers can be tested without Google.
/// </summary>
public interface IGooglePlayClient
{
    /// <summary>False until a service account key is configured.</summary>
    bool IsConfigured { get; }

    /// <summary>The subscription behind a purchase token; null when Google does not know it.</summary>
    Task<SubscriptionPurchaseV2?> GetSubscriptionAsync(string purchaseToken, CancellationToken ct);

    /// <summary>
    /// Tells Google the purchase was delivered. Without it Google refunds the purchase after
    /// three days, so it is done as soon as the server has recorded it.
    /// </summary>
    Task AcknowledgeAsync(string productId, string purchaseToken, CancellationToken ct);
}

public sealed class GooglePlayClient : IGooglePlayClient
{
    private readonly GooglePlayOptions options;
    private readonly ILogger<GooglePlayClient> logger;
    private readonly Lazy<AndroidPublisherService?> service;

    public GooglePlayClient(IOptions<GooglePlayOptions> options, ILogger<GooglePlayClient> logger)
    {
        this.options = options.Value;
        this.logger = logger;
        service = new Lazy<AndroidPublisherService?>(Create);
    }

    public bool IsConfigured => service.Value is not null;

    private AndroidPublisherService? Create()
    {
        var path = options.ServiceAccountKeyFile;
        if (string.IsNullOrWhiteSpace(path)) return null;

        if (!File.Exists(path))
        {
            logger.LogError("Google Play service account key not found at {Path}", path);
            return null;
        }

        var credential = CredentialFactory.FromFile<ServiceAccountCredential>(path)
            .ToGoogleCredential()
            .CreateScoped(AndroidPublisherService.Scope.Androidpublisher);

        return new AndroidPublisherService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "TripleBackend"
        });
    }

    public async Task<SubscriptionPurchaseV2?> GetSubscriptionAsync(string purchaseToken, CancellationToken ct)
    {
        var api = service.Value ?? throw new InvalidOperationException("Google Play is not configured");

        try
        {
            return await api.Purchases.Subscriptionsv2.Get(options.PackageName, purchaseToken).ExecuteAsync(ct);
        }
        catch (Google.GoogleApiException ex) when (ex.HttpStatusCode is System.Net.HttpStatusCode.NotFound
                                                       or System.Net.HttpStatusCode.Gone
                                                       or System.Net.HttpStatusCode.BadRequest)
        {
            // An invented, mistyped or long-expired token: not a subscription, and not an outage.
            logger.LogWarning("Google Play does not know the purchase token ({Status})", ex.HttpStatusCode);
            return null;
        }
    }

    public async Task AcknowledgeAsync(string productId, string purchaseToken, CancellationToken ct)
    {
        var api = service.Value ?? throw new InvalidOperationException("Google Play is not configured");

        await api.Purchases.Subscriptions
            .Acknowledge(new SubscriptionPurchasesAcknowledgeRequest(), options.PackageName, productId, purchaseToken)
            .ExecuteAsync(ct);
    }
}
