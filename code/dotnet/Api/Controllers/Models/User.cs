namespace Api.Controllers.Models;

/// <summary>
/// A user in a backup. <paramref name="isAdmin"/> is null in backups made before admins
/// existed; a restore then keeps the user's current flag. <paramref name="ReminderTime"/> is the
/// user's daily reminder time ("HH:mm"), null for the default (and in older backups).
/// </summary>
public record User(string UserId, bool? isAdmin = null, string? ReminderTime = null);
