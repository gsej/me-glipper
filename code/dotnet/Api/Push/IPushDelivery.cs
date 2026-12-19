using Api.Controllers.Models;

namespace Api.Push;

public enum PushDeliveryResult
{
    /// <summary>The push service accepted the message.</summary>
    Delivered,

    /// <summary>The push service says the subscription no longer exists (404/410).</summary>
    Expired,

    /// <summary>Anything else: a different error status, or the service couldn't be reached.</summary>
    Failed,
}

/// <summary>Hands one encrypted message to a subscription's push service. Faked in tests.</summary>
public interface IPushDelivery
{
    Task<PushDeliveryResult> DeliverAsync(PushSubscriptionEntity subscription, string payload);
}
