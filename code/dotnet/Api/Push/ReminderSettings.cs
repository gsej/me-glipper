using System.Globalization;

namespace Api.Push;

/// <summary>
/// The <c>Reminders</c> config section: the default reminder time, the time zone reminder times
/// and "today" are in, and whether the daily job runs (off in tests). Validated at startup.
/// </summary>
public class ReminderSettings
{
    public const string Section = "Reminders";

    /// <summary>The format reminder times are stored and exchanged in.</summary>
    public const string TimeFormat = "HH:mm";

    public TimeOnly DefaultTime { get; }
    public TimeZoneInfo TimeZone { get; }
    public bool Enabled { get; }

    public ReminderSettings(IConfiguration configuration)
    {
        var section = configuration.GetSection(Section);

        DefaultTime = TryParseTime(section["DefaultTime"], out var time)
            ? time
            : throw new InvalidOperationException($"{Section}:DefaultTime must be a time like 08:00.");

        var zoneId = section["TimeZone"] is { Length: > 0 } id
            ? id
            : throw new InvalidOperationException($"{Section}:TimeZone configuration is missing.");
        TimeZone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);

        Enabled = section.GetValue("Enabled", true);
    }

    public static bool TryParseTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static string FormatTime(TimeOnly time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);
}
