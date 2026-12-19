using System.Text.Json;
using Api.DataAccess;

namespace Api.Push;

/// <summary>A notification: tapping it opens the app at <paramref name="Url"/>.</summary>
public record PushNotification(string Title, string Body, string Url = "/");

/// <summary>How a send to all of a user's devices went.</summary>
public record PushSendResult(int Devices, int Delivered, int Expired, int Failed);

/// <summary>
/// Sends a notification to every device a user has subscribed, removing subscriptions the push
/// service says have expired.
/// </summary>
public class PushSender
{
    private readonly PushSubscriptionRepository _repository;
    private readonly IPushDelivery _delivery;

    public PushSender(PushSubscriptionRepository repository, IPushDelivery delivery)
    {
        _repository = repository;
        _delivery = delivery;
    }

    public async Task<PushSendResult> SendToUserAsync(string userId, PushNotification notification)
    {
        var subscriptions = await _repository.GetForUserAsync(userId);
        var payload = ToPayload(notification);

        int delivered = 0, expired = 0, failed = 0;
        foreach (var subscription in subscriptions)
        {
            switch (await _delivery.DeliverAsync(subscription, payload))
            {
                case PushDeliveryResult.Delivered:
                    delivered++;
                    break;
                case PushDeliveryResult.Expired:
                    expired++;
                    await _repository.DeleteByEndpointAsync(subscription.Endpoint);
                    break;
                default:
                    failed++;
                    break;
            }
        }

        return new PushSendResult(subscriptions.Count, delivered, expired, failed);
    }

    /// <summary>
    /// The JSON the Angular service worker (ngsw-worker.js) expects: it shows <c>notification</c>
    /// as is, and on a tap focuses an open app window or opens one at the URL.
    /// </summary>
    public static string ToPayload(PushNotification notification) =>
        JsonSerializer.Serialize(new
        {
            notification = new
            {
                title = notification.Title,
                body = notification.Body,
                icon = "icons/icon-syringe.png",
                data = new
                {
                    onActionClick = new
                    {
                        @default = new { operation = "navigateLastFocusedOrOpen", url = notification.Url },
                    },
                },
            },
        });
}
