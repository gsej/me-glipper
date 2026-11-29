using Api.Controllers.Models;
using Api.DataAccess;
using Api.Filters;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/medications")]
[ServiceFilter(typeof(ApiKeyAuthFilter))]
public class MedicationsController : ControllerBase
{
    private readonly MedicationRepository _medicationRepository;
    private readonly UserMedicationRepository _userMedicationRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public MedicationsController(
        MedicationRepository medicationRepository,
        UserMedicationRepository userMedicationRepository,
        IHttpContextAccessor httpContextAccessor)
    {
        _medicationRepository = medicationRepository;
        _userMedicationRepository = userMedicationRepository;
        _httpContextAccessor = httpContextAccessor;
    }

    private string UserId => (string)_httpContextAccessor.HttpContext!.Items[ApiKeyAuthFilter.UserIdKeyname]!;

    /// <summary>The medications and the current user's settings, in display order.</summary>
    [HttpGet]
    public async Task<IEnumerable<Medication>> GetAll()
    {
        var settings = (await _userMedicationRepository.GetAllAsync(UserId))
            .ToDictionary(s => s.MedicationId);

        return (await _medicationRepository.GetAllAsync())
            .Select(m => new Medication(
                m.MedicationId,
                m.Name,
                m.DefaultDosingIntervalDays,
                settings.TryGetValue(m.MedicationId, out var setting) ? setting.DosingIntervalDays : null,
                m.HalfLifeHours,
                m.Bioavailability,
                m.TmaxHours,
                m.ChartColor));
    }

    /// <summary>Sets the user's whole-day dosing interval override, or null to use the default.</summary>
    [HttpPut("{medicationName}/dosing-interval")]
    public async Task<IActionResult> PutDosingInterval(
        string medicationName,
        [FromBody] UpdateDosingIntervalRequest request)
    {
        var medication = await _medicationRepository.GetByNameAsync(medicationName);
        if (medication == null)
        {
            return BadRequest($"Unknown medication '{medicationName}'.");
        }

        await _userMedicationRepository.UpsertAsync(
            new UserMedicationEntity(UserId, medication.MedicationId, request.DosingIntervalDays));
        return NoContent();
    }
}
