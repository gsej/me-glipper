namespace Api.Controllers.Models;

public class UserEntity
{
    public UserEntity()
    {
    }

    public UserEntity(string userId, bool isAdmin = false)
    {
        UserId = userId;
        IsAdmin = isAdmin;
    }

    public string UserId { get; init; } = null!;

    /// <summary>Admins can view every user and change their admin flag (see UserController).</summary>
    public bool IsAdmin { get; set; }
}
