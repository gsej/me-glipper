using System.Net;
using Api.Controllers.Models;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;

namespace Api.Push;

/// <summary>Web Push delivery through Lib.Net.Http.WebPush, signed with the VAPID key pair.</summary>
public class WebPushDelivery : IPushDelivery
{
    // How long a push service keeps trying a phone that is offline. Reminders are about a day,
    // so there is no point delivering one much later.
    private const int TimeToLiveSeconds = 12 * 60 * 60;

    private readonly PushServiceClient _client;
    private readonly ILogger<WebPushDelivery> _logger;

    public WebPushDelivery(HttpClient httpClient, VapidSettings vapid, ILogger<WebPushDelivery> logger)
    {
        _logger = logger;
        _client = new PushServiceClient(httpClient)
        {
            DefaultAuthentication = new VapidAuthentication(vapid.PublicKey, vapid.PrivateKey)
            {
                Subject = vapid.Subject,
            },
        };
    }

    public async Task<PushDeliveryResult> DeliverAsync(PushSubscriptionEntity subscription, string payload)
    {
        var target = new PushSubscription
        {
            Endpoint = subscription.Endpoint,
            Keys = new Dictionary<string, string>
            {
                ["p256dh"] = subscription.P256dh,
                ["auth"] = subscription.Auth,
            },
        };
        var message = new PushMessage(payload)
        {
            TimeToLive = TimeToLiveSeconds,
            Urgency = PushMessageUrgency.High,
        };

        try
        {
            await _client.RequestPushMessageDeliveryAsync(target, message);
            return PushDeliveryResult.Delivered;
        }
        catch (PushServiceClientException ex)
            when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return PushDeliveryResult.Expired;
        }
        catch (Exception ex) when (ex is PushServiceClientException or HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Push to {Host} failed", new Uri(subscription.Endpoint).Host);
            return PushDeliveryResult.Failed;
        }
    }
}
