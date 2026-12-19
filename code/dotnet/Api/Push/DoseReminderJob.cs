using Api.Controllers.Levels;
using Api.DataAccess;

namespace Api.Push;

/// <summary>
/// One pass of the daily reminders: each user with a push subscription whose reminder time has
/// passed today, and who hasn't had today's yet, is sent their own due doses and those of the
/// users they manage (see <see cref="DoseReminderPlanner"/>). Run every few minutes by
/// <see cref="DoseReminderService"/>.
/// </summary>
public class DoseReminderJob
{
    private readonly UserRepository _userRepository;
    private readonly NextDoseService _nextDoseService;
    private readonly PushSender _sender;
    private readonly ReminderSettings _settings;
    private readonly ILogger<DoseReminderJob> _logger;

    public DoseReminderJob(
        UserRepository userRepository,
        NextDoseService nextDoseService,
        PushSender sender,
        ReminderSettings settings,
        ILogger<DoseReminderJob> logger)
    {
        _userRepository = userRepository;
        _nextDoseService = nextDoseService;
        _sender = sender;
        _settings = settings;
        _logger = logger;
    }

    public async Task RunOnceAsync(DateTime nowUtc)
    {
        var timeZone = _settings.TimeZone;
        var today = DoseReminderPlanner.LocalDate(nowUtc, timeZone);
        IReadOnlyList<Controllers.Models.ManagesRecord>? manages = null;

        foreach (var candidate in await _userRepository.GetReminderCandidatesAsync())
        {
            var reminderTime = ReminderSettings.TryParseTime(candidate.ReminderTime, out var time)
                ? time
                : _settings.DefaultTime;
            if (!DoseReminderPlanner.IsDue(nowUtc, timeZone, reminderTime, candidate.LastSentOn))
                continue;

            try
            {
                manages ??= await _userRepository.GetManagesAsync();
                var subjects = new List<ReminderSubject>
                {
                    new(null, await _nextDoseService.GetNextDosesAsync(candidate.UserId, nowUtc)),
                };
                foreach (var managed in manages.Where(m => m.ManagerUserId == candidate.UserId))
                {
                    subjects.Add(new ReminderSubject(
                        managed.ManagedUserId,
                        await _nextDoseService.GetNextDosesAsync(managed.ManagedUserId, nowUtc)));
                }

                var notification = DoseReminderPlanner.Plan(today, timeZone, subjects);
                if (notification is not null)
                {
                    var result = await _sender.SendToUserAsync(candidate.UserId, notification);
                    _logger.LogInformation(
                        "Dose reminder for {UserId}: {Items} item(s), {Delivered}/{Devices} device(s) delivered, {Failed} failed, {Expired} expired",
                        candidate.UserId, notification.Body.Split('\n').Length,
                        result.Delivered, result.Devices, result.Failed, result.Expired);

                    // Every device failed (the push service down?): try again on the next run.
                    // Nothing was delivered, so that can't send anyone a reminder twice.
                    if (result.Delivered == 0 && result.Failed > 0)
                        continue;
                }

                await _userRepository.MarkReminderSentAsync(candidate.UserId, today);
            }
            catch (Exception ex)
            {
                // Left unmarked, so the next run tries again; other users still get theirs.
                _logger.LogError(ex, "Dose reminder for {UserId} failed", candidate.UserId);
            }
        }
    }
}
