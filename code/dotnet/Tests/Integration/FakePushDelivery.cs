using System.Collections.Concurrent;
using Api.Controllers.Models;
using Api.Push;

namespace Tests.Integration;

/// <summary>
/// Records every delivery instead of sending it. Endpoints in <see cref="Results"/> get that
/// result; all others are delivered.
/// </summary>
public class FakePushDelivery : IPushDelivery
{
    public ConcurrentQueue<(string Endpoint, string Payload)> Sent { get; } = new();

    public ConcurrentDictionary<string, PushDeliveryResult> Results { get; } = new();

    public Task<PushDeliveryResult> DeliverAsync(PushSubscriptionEntity subscription, string payload)
    {
        Sent.Enqueue((subscription.Endpoint, payload));
        return Task.FromResult(Results.GetValueOrDefault(subscription.Endpoint, PushDeliveryResult.Delivered));
    }
}
