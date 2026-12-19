using Api.Controllers.Levels;

namespace Api.Push;

/// <summary>
/// One person's next doses for a reminder: <paramref name="Name"/> is null for the recipient
/// themselves, or the managed user's id.
/// </summary>
public record ReminderSubject(string? Name, IReadOnlyList<NextDose> NextDoses);

/// <summary>
/// The pure parts of the daily reminder: when a user's reminder is due, and what it says. All
/// days are calendar dates in the reminder time zone.
/// </summary>
public static class DoseReminderPlanner
{
    /// <summary>The local date for <paramref name="nowUtc"/>.</summary>
    public static DateOnly LocalDate(DateTime nowUtc, TimeZoneInfo timeZone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timeZone));

    /// <summary>
    /// Whether to deal with a user's reminder now: their reminder time has passed today, and
    /// today's hasn't been dealt with yet. A run that misses the time (a restart) still sends,
    /// later the same day; a time skipped by a clock change counts as passed once the clocks
    /// have moved past it.
    /// </summary>
    public static bool IsDue(DateTime nowUtc, TimeZoneInfo timeZone, TimeOnly reminderTime, DateOnly? lastSentOn)
    {
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timeZone);
        return lastSentOn != DateOnly.FromDateTime(localNow) && TimeOnly.FromDateTime(localNow) >= reminderTime;
    }

    /// <summary>
    /// The reminder for <paramref name="today"/>, or null when nothing is due: every dose due
    /// today, and every dose that was due yesterday and still hasn't been logged (logging it
    /// moves the due date on). Doses overdue by longer aren't reminded again. Paused
    /// medications are left out. The recipient's own doses come first, then each managed user's,
    /// in the order given.
    /// </summary>
    public static PushNotification? Plan(DateOnly today, TimeZoneInfo timeZone, IEnumerable<ReminderSubject> subjects)
    {
        var yesterday = today.AddDays(-1);
        var lines = new List<string>();

        foreach (var subject in subjects)
        {
            foreach (var dose in subject.NextDoses.Where(d => d.PausedAt is null).OrderBy(d => d.NextDueAt))
            {
                var dueOn = LocalDate(dose.NextDueAt, timeZone);
                var when = dueOn == today ? "due today" : dueOn == yesterday ? "due yesterday" : null;
                if (when is null)
                    continue;

                var what = subject.Name is null ? dose.MedicationName : $"{subject.Name}, {dose.MedicationName}";
                lines.Add($"{what}: {when}");
            }
        }

        if (lines.Count == 0)
            return null;

        return new PushNotification(lines.Count == 1 ? "Dose due" : "Doses due", string.Join("\n", lines));
    }
}
