namespace Api.Controllers.Models;

/// <summary>
/// One device's Web Push subscription. <paramref name="Endpoint"/> is the push service URL the
/// browser handed out and identifies the device; <paramref name="P256dh"/> and
/// <paramref name="Auth"/> are the keys messages to it are encrypted with.
/// </summary>
public record PushSubscriptionEntity(
    string Endpoint,
    string UserId,
    string P256dh,
    string Auth,
    DateTime CreatedAt);
