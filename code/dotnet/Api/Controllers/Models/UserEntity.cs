namespace Api.Controllers.Models;

public class UserEntity
{
    public UserEntity()
    {
    }

    public UserEntity(string userId, bool isAdmin = false, string? oidcSubject = null)
    {
        UserId = userId;
        IsAdmin = isAdmin;
        OidcSubject = oidcSubject;
    }

    public string UserId { get; init; } = null!;

    /// <summary>Admins can view every user and change their admin flag (see UserController).</summary>
    public bool IsAdmin { get; set; }

    /// <summary>The user's daily reminder time ("HH:mm"), or null for the default (see ReminderSettings).</summary>
    public string? ReminderTime { get; init; }

    /// <summary>Their permanent ID in Keycloak; null until they first sign in there.</summary>
    public string? OidcSubject { get; init; }
}
