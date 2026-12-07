namespace Api.Controllers.Models;

/// <summary>
/// A user in a backup. <paramref name="isAdmin"/> is null in backups made before admins
/// existed; a restore then keeps the user's current flag.
/// </summary>
public record User(string UserId, bool? isAdmin = null);
