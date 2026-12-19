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
/// The caller's daily reminder time: <paramref name="ReminderTime"/> ("HH:mm") or null for
/// <paramref name="DefaultTime"/>, both in <paramref name="TimeZone"/>.
/// </summary>
public record ReminderTimeDetails(string? ReminderTime, string DefaultTime, string TimeZone);

/// <summary>"HH:mm", or null to use the default.</summary>
public record UpdateReminderTimeRequest(string? ReminderTime);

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
    private readonly UserRepository _userRepository;
    private readonly ReminderSettings _reminderSettings;

    public PushController(
        PushSubscriptionRepository repository,
        PushSender sender,
        VapidSettings vapid,
        UserRepository userRepository,
        ReminderSettings reminderSettings)
    {
        _repository = repository;
        _sender = sender;
        _vapid = vapid;
        _userRepository = userRepository;
        _reminderSettings = reminderSettings;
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

    /// <summary>The caller's daily reminder time.</summary>
    [HttpGet("reminder-time")]
    public async Task<ReminderTimeDetails> GetReminderTime()
    {
        // The auth filter guarantees the caller's row exists.
        var user = await _userRepository.GetByIdAsync(RealUserId);
        return ToDetails(user!.ReminderTime);
    }

    /// <summary>Sets the caller's daily reminder time ("HH:mm"), or null for the default.</summary>
    [HttpPut("reminder-time")]
    public async Task<ActionResult<ReminderTimeDetails>> SetReminderTime(UpdateReminderTimeRequest request)
    {
        string? reminderTime = null;
        if (request.ReminderTime is not null)
        {
            if (!ReminderSettings.TryParseTime(request.ReminderTime, out var time))
                return BadRequest("ReminderTime must be a time like 08:00");
            reminderTime = ReminderSettings.FormatTime(time);
        }

        await _userRepository.SetReminderTimeAsync(RealUserId, reminderTime);
        return ToDetails(reminderTime);
    }

    private ReminderTimeDetails ToDetails(string? reminderTime) =>
        new(reminderTime, ReminderSettings.FormatTime(_reminderSettings.DefaultTime), _reminderSettings.TimeZone.Id);

    /// <summary>Sends a test notification to every device the caller has subscribed.</summary>
    [HttpPost("test")]
    public async Task<PushSendResult> SendTest() =>
        await _sender.SendToUserAsync(
            RealUserId,
            new PushNotification("Test from me-glipper", "Reminders are working on this device."));
}
