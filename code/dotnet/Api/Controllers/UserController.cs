using Api.Controllers.Models;
using Api.DataAccess;
using Api.Filters;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>
/// A user as the API returns it, to the user themselves or to an admin. <see cref="Manages"/>
/// lists the users this user manages; <see cref="ManagedBy"/> the users who manage them.
/// </summary>
public record UserDetails(
    string UserId,
    bool IsAdmin,
    IReadOnlyList<string> Manages,
    IReadOnlyList<string> ManagedBy)
{
    public static UserDetails From(UserEntity entity, IEnumerable<ManagesRecord> manages)
    {
        var all = manages.ToList();
        return new(
            entity.UserId,
            entity.IsAdmin,
            all.Where(m => m.ManagerUserId == entity.UserId).Select(m => m.ManagedUserId).ToList(),
            all.Where(m => m.ManagedUserId == entity.UserId).Select(m => m.ManagerUserId).ToList());
    }
}

/// <summary>
/// <c>/api/me</c>: the user the request acts as, plus who is really calling. <see cref="RealUserId"/>
/// is null unless acting as a managed user; <see cref="CanActAs"/> is the real caller's managed
/// users, so a client can offer the switch whoever it is currently acting as.
/// </summary>
public record MeDetails(
    string UserId,
    bool IsAdmin,
    IReadOnlyList<string> Manages,
    IReadOnlyList<string> ManagedBy,
    string? RealUserId,
    IReadOnlyList<string> CanActAs);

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

    private string? RealUserId => HttpContext.Items[ApiKeyAuthFilter.RealUserIdKeyname] as string;

    [HttpGet("/api/me")]
    public async Task<MeDetails> GetMe()
    {
        // The auth filter guarantees the caller's row exists, and a managed user's row
        // exists because the Manages row refers to it.
        var user = await _userRepository.GetByIdAsync(UserId);
        var manages = await _userRepository.GetManagesAsync();
        var details = UserDetails.From(user!, manages);
        var realUserId = RealUserId ?? UserId;
        var canActAs = manages.Where(m => m.ManagerUserId == realUserId).Select(m => m.ManagedUserId).ToList();
        return new MeDetails(
            details.UserId, details.IsAdmin, details.Manages, details.ManagedBy, RealUserId, canActAs);
    }

    [HttpGet("/api/users")]
    [ServiceFilter(typeof(AdminFilter))]
    public async Task<IEnumerable<UserDetails>> GetAll()
    {
        var manages = await _userRepository.GetManagesAsync();
        return (await _userRepository.GetAllAsync()).Select(user => UserDetails.From(user, manages));
    }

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

        return UserDetails.From(entity, await _userRepository.GetManagesAsync());
    }

    /// <summary>Makes <paramref name="managerId"/> manage <paramref name="managedId"/>. Idempotent.</summary>
    [HttpPut("/api/users/{managerId}/manages/{managedId}")]
    [ServiceFilter(typeof(AdminFilter))]
    public async Task<ActionResult<UserDetails>> AddManages(string managerId, string managedId)
    {
        if (managerId == managedId)
            return BadRequest("A user can't manage themselves");

        var manager = await _userRepository.GetByIdAsync(managerId);
        if (manager == null || await _userRepository.GetByIdAsync(managedId) == null)
            return NotFound();

        await _userRepository.AddManagesAsync(managerId, managedId);
        return UserDetails.From(manager, await _userRepository.GetManagesAsync());
    }

    /// <summary>Stops <paramref name="managerId"/> managing <paramref name="managedId"/>. Idempotent.</summary>
    [HttpDelete("/api/users/{managerId}/manages/{managedId}")]
    [ServiceFilter(typeof(AdminFilter))]
    public async Task<ActionResult<UserDetails>> RemoveManages(string managerId, string managedId)
    {
        var manager = await _userRepository.GetByIdAsync(managerId);
        if (manager == null)
            return NotFound();

        await _userRepository.RemoveManagesAsync(managerId, managedId);
        return UserDetails.From(manager, await _userRepository.GetManagesAsync());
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
