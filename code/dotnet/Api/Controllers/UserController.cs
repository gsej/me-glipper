using Api.Controllers.Models;
using Api.DataAccess;
using Api.Filters;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>A user as the API returns it, to the user themselves or to an admin.</summary>
public record UserDetails(string UserId, bool IsAdmin)
{
    public static UserDetails From(UserEntity entity) => new(entity.UserId, entity.IsAdmin);
}

public record UpdateUserRequest(bool IsAdmin);

/// <summary>
/// The calling user (<c>/api/me</c>), and, for admins only, every user (<c>/api/users</c>).
/// Users are created by authenticating (see <see cref="ApiKeyAuthFilter"/>), not here.
/// </summary>
[ApiController]
[ServiceFilter(typeof(ApiKeyAuthFilter))]
public class UserController : ControllerBase
{
    private readonly UserRepository _userRepository;

    public UserController(UserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    private string UserId => (string)HttpContext.Items[ApiKeyAuthFilter.UserIdKeyname]!;

    [HttpGet("/api/me")]
    public async Task<UserDetails> GetMe()
    {
        // The auth filter guarantees the caller's row exists.
        var user = await _userRepository.GetByIdAsync(UserId);
        return UserDetails.From(user!);
    }

    [HttpGet("/api/users")]
    [ServiceFilter(typeof(AdminFilter))]
    public async Task<IEnumerable<UserDetails>> GetAll() =>
        (await _userRepository.GetAllAsync()).Select(UserDetails.From);

    [HttpPut("/api/users/{userId}")]
    [ServiceFilter(typeof(AdminFilter))]
    public async Task<ActionResult<UserDetails>> Update(string userId, UpdateUserRequest request)
    {
        // Stops the last (or only) admin locking everyone out.
        if (userId == UserId && !request.IsAdmin)
            return BadRequest("You can't remove your own admin rights");

        var entity = new UserEntity(userId, request.IsAdmin);
        if (!await _userRepository.UpdateAsync(entity))
            return NotFound();

        return UserDetails.From(entity);
    }
}
