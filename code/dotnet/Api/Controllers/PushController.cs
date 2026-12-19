using Api.Controllers.Models;
using Api.DataAccess;
using Api.Filters;
using Api.Push;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

public record PushPublicKey(string PublicKey);

/// <summary>A browser's PushSubscription, as its toJSON() gives it, flattened.</summary>
public record PushSubscriptionRequest(string Endpoint, string P256dh, string Auth);

public record PushUnsubscribeRequest(string Endpoint);

/// <summary>
/// Web Push: devices subscribe here to get reminders, and can ask for a test notification.
/// A device belongs to whoever is holding it, so everything here is for the real caller, also
/// while they are acting as a managed user.
/// </summary>
[ApiController]
[Route("api/push")]
[ServiceFilter(typeof(ApiKeyAuthFilter))]
public class PushController : ControllerBase
{
    private readonly PushSubscriptionRepository _repository;
    private readonly PushSender _sender;
    private readonly VapidSettings _vapid;

    public PushController(PushSubscriptionRepository repository, PushSender sender, VapidSettings vapid)
    {
        _repository = repository;
        _sender = sender;
        _vapid = vapid;
    }

    private string RealUserId =>
        HttpContext.Items[ApiKeyAuthFilter.RealUserIdKeyname] as string
        ?? (string)HttpContext.Items[ApiKeyAuthFilter.UserIdKeyname]!;

    /// <summary>The VAPID public key a browser subscribes with (PushManager.subscribe's applicationServerKey).</summary>
    [HttpGet("public-key")]
    public PushPublicKey GetPublicKey() => new(_vapid.PublicKey);

    /// <summary>Saves this device's subscription. Idempotent: subscribing again just refreshes it.</summary>
    [HttpPost("subscriptions")]
    public async Task<IActionResult> Subscribe(PushSubscriptionRequest request)
    {
        // The server will POST to the endpoint, so only accept an absolute https URL.
        if (!Uri.TryCreate(request.Endpoint, UriKind.Absolute, out var endpoint)
            || endpoint.Scheme != Uri.UriSchemeHttps)
            return BadRequest("Endpoint must be an https URL");
        if (string.IsNullOrWhiteSpace(request.P256dh) || string.IsNullOrWhiteSpace(request.Auth))
            return BadRequest("P256dh and Auth are required");

        await _repository.UpsertAsync(new PushSubscriptionEntity(
            request.Endpoint, RealUserId, request.P256dh, request.Auth, DateTime.UtcNow));
        return NoContent();
    }

    /// <summary>Removes this device's subscription. Idempotent.</summary>
    [HttpDelete("subscriptions")]
    public async Task<IActionResult> Unsubscribe(PushUnsubscribeRequest request)
    {
        await _repository.DeleteAsync(RealUserId, request.Endpoint);
        return NoContent();
    }

    /// <summary>Sends a test notification to every device the caller has subscribed.</summary>
    [HttpPost("test")]
    public async Task<PushSendResult> SendTest() =>
        await _sender.SendToUserAsync(
            RealUserId,
            new PushNotification("Test from me-glipper", "Reminders are working on this device."));
}
