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

/// <summary>A user's dosing interval for one medication, as an admin sees it.</summary>
public record UserMedicationSetting(
    string MedicationName,
    double DefaultDosingIntervalDays,
    int? DosingIntervalDays);

/// <summary>
/// The calling user (<c>/api/me</c>), and, for admins only, every user (<c>/api/users</c>) and
/// each user's dosing intervals. Users are created by authenticating (see <see cref="ApiKeyAuthFilter"/>), not here.
/// </summary>
[ApiController]
[ServiceFilter(typeof(ApiKeyAuthFilter))]
public class UserController : ControllerBase
{
    private readonly UserRepository _userRepository;
    private readonly MedicationRepository _medicationRepository;
    private readonly UserMedicationRepository _userMedicationRepository;

    public UserController(
        UserRepository userRepository,
        MedicationRepository medicationRepository,
        UserMedicationRepository userMedicationRepository)
    {
        _userRepository = userRepository;
        _medicationRepository = medicationRepository;
        _userMedicationRepository = userMedicationRepository;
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

    /// <summary>The user's dosing interval for every medication, in display order.</summary>
    [HttpGet("/api/users/{userId}/medications")]
    [ServiceFilter(typeof(AdminFilter))]
    public async Task<ActionResult<IEnumerable<UserMedicationSetting>>> GetMedications(string userId)
    {
        if (await _userRepository.GetByIdAsync(userId) == null)
            return NotFound();

        var settings = (await _userMedicationRepository.GetAllAsync(userId))
            .ToDictionary(s => s.MedicationId);

        return Ok((await _medicationRepository.GetAllAsync())
            .Select(m => new UserMedicationSetting(
                m.Name,
                m.DefaultDosingIntervalDays,
                settings.TryGetValue(m.MedicationId, out var setting) ? setting.DosingIntervalDays : null)));
    }

    /// <summary>
    /// Sets the user's whole-day dosing interval override, or null to use the default. Never pauses
    /// or resumes the medication.
    /// </summary>
    [HttpPut("/api/users/{userId}/medications/{medicationName}/dosing-interval")]
    [ServiceFilter(typeof(AdminFilter))]
    public async Task<IActionResult> PutDosingInterval(
        string userId,
        string medicationName,
        [FromBody] UpdateDosingIntervalRequest request)
    {
        if (await _userRepository.GetByIdAsync(userId) == null)
            return NotFound();

        var medication = await _medicationRepository.GetByNameAsync(medicationName);
        if (medication == null)
            return BadRequest($"Unknown medication '{medicationName}'.");

        await _userMedicationRepository.UpsertAsync(
            new UserMedicationEntity(userId, medication.MedicationId, request.DosingIntervalDays));
        return NoContent();
    }
}
