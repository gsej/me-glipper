namespace Api.Controllers.Models;

/// <summary>
/// A user who has at least one push subscription, as the daily reminder job sees them.
/// <paramref name="ReminderTime"/> is "HH:mm" or null for the default; <paramref name="LastSentOn"/>
/// is the local date their last reminder was dealt with.
/// </summary>
public record ReminderCandidate(string UserId, string? ReminderTime, DateOnly? LastSentOn);
