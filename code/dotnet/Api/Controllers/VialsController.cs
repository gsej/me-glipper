using Api.Controllers.Models;
using Api.DataAccess;
using Api.Filters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;

namespace Api.Controllers;

/// <summary>
/// The user's vials of each medication: what each was made up with (mg in ml), when it was
/// started and, once used up, when it was finished. At most one vial of a medication is active.
/// Each change to a vial is also recorded in its history (see <see cref="GetHistory"/>).
/// </summary>
[ApiController]
[Route("api/vials")]
[ServiceFilter(typeof(ApiKeyAuthFilter))]
public class VialsController : ControllerBase
{
    private readonly VialRepository _vialRepository;
    private readonly VialEventRepository _vialEventRepository;
    private readonly MedicationRepository _medicationRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public VialsController(
        VialRepository vialRepository,
        VialEventRepository vialEventRepository,
        MedicationRepository medicationRepository,
        IHttpContextAccessor httpContextAccessor)
    {
        _vialRepository = vialRepository;
        _vialEventRepository = vialEventRepository;
        _medicationRepository = medicationRepository;
        _httpContextAccessor = httpContextAccessor;
    }

    private string UserId => (string)_httpContextAccessor.HttpContext!.Items[ApiKeyAuthFilter.UserIdKeyname]!;

    /// <summary>The user's active vials, in medication display order. Medications with no active vial are left out.</summary>
    [HttpGet]
    public async Task<IEnumerable<VialRecord>> GetActive() =>
        (await _vialRepository.GetActiveAsync(UserId)).Select(ToRecord);

    /// <summary>
    /// All the user's vials, active and finished, each with its history: active vials first (in
    /// medication display order), then finished ones, most recently started first.
    /// </summary>
    [HttpGet("history")]
    public async Task<IEnumerable<VialHistoryRecord>> GetHistory()
    {
        var userId = UserId;
        var vials = await _vialRepository.GetForUserAsync(userId);
        var events = (await _vialEventRepository.GetForUserAsync(userId))
            .ToLookup(e => e.VialId);
        return vials.Select(v => new VialHistoryRecord(
            ToRecord(v), events[v.VialId].Select(ToRecord).ToList()));
    }

    /// <summary>Starts a new vial of a medication. 409 if the user already has an active vial of it.</summary>
    [HttpPost]
    public async Task<IActionResult> Start([FromBody] StartVialRequest request)
    {
        var medication = await _medicationRepository.GetByNameAsync(request.MedicationName!);
        if (medication == null)
        {
            return BadRequest($"Unknown medication '{request.MedicationName}'.");
        }

        var userId = UserId;
        if ((await _vialRepository.GetActiveAsync(userId)).Any(v => v.MedicationId == medication.MedicationId))
        {
            return ActiveVialConflict(medication.Name);
        }

        var entity = new VialEntity(
            Guid.NewGuid(), userId, medication.MedicationId, request.InitialAmountMg, request.InitialVolumeMl,
            request.StartedOn!.Value, notes: NullIfBlank(request.Notes), description: NullIfBlank(request.Description))
        {
            MedicationName = medication.Name,
        };
        try
        {
            await _vialRepository.StartAsync(entity, DateTime.UtcNow);
        }
        catch (SqliteException e) when (VialRepository.IsActiveVialConflict(e))
        {
            // Another request started one between the check above and the insert.
            return ActiveVialConflict(medication.Name);
        }

        return StatusCode(StatusCodes.Status201Created, ToRecord(entity));
    }

    /// <summary>
    /// Corrects a vial's contents, start date, remaining amount (e.g. after a spillage), note and description.
    /// Finished vials can be corrected too.
    /// </summary>
    [HttpPut("{vialId:guid}")]
    public async Task<IActionResult> Update(Guid vialId, [FromBody] UpdateVialRequest request)
    {
        var entity = await _vialRepository.GetByIdAsync(vialId, UserId);
        if (entity == null)
        {
            return NotFound();
        }
        if (entity.FinishedOn is { } finishedOn && request.StartedOn!.Value > finishedOn)
        {
            return BadRequest("A vial can't start after the date it was finished.");
        }

        var notes = NullIfBlank(request.Notes);
        var description = NullIfBlank(request.Description);
        var corrected =
            entity.InitialAmountMg != request.InitialAmountMg ||
            entity.InitialVolumeMl != request.InitialVolumeMl ||
            entity.StartedOn != request.StartedOn!.Value ||
            entity.Notes != notes ||
            entity.Description != description;
        var remainingSet = entity.RemainingMg != request.RemainingMg!.Value;

        entity.InitialAmountMg = request.InitialAmountMg;
        entity.InitialVolumeMl = request.InitialVolumeMl;
        entity.StartedOn = request.StartedOn!.Value;
        entity.RemainingMg = request.RemainingMg!.Value;
        entity.Notes = notes;
        entity.Description = description;

        // Record what changed: a correction to the contents, start date, note or description, and/or a new
        // remaining amount. Saving with nothing changed records nothing.
        var now = DateTime.UtcNow;
        var events = new List<VialEventEntity>();
        if (corrected)
        {
            events.Add(new VialEventEntity
            {
                VialId = vialId,
                EventType = VialEventTypes.Corrected,
                OccurredAt = now,
                InitialAmountMg = entity.InitialAmountMg,
                InitialVolumeMl = entity.InitialVolumeMl,
                StartedOn = entity.StartedOn,
                Notes = entity.Notes,
                Description = entity.Description,
            });
        }
        if (remainingSet)
        {
            events.Add(new VialEventEntity
            {
                VialId = vialId,
                EventType = VialEventTypes.RemainingSet,
                OccurredAt = now,
                AmountMg = entity.RemainingMg,
            });
        }
        await _vialRepository.UpdateAsync(entity, events);
        return NoContent();
    }

    /// <summary>Marks an active vial finished, so the medication has no active vial until another is started.</summary>
    [HttpPost("{vialId:guid}/finish")]
    public async Task<IActionResult> Finish(Guid vialId, [FromBody] FinishVialRequest request)
    {
        var entity = await _vialRepository.GetByIdAsync(vialId, UserId);
        if (entity == null)
        {
            return NotFound();
        }
        if (entity.FinishedOn != null)
        {
            return Conflict("The vial is already finished.");
        }
        if (request.FinishedOn!.Value < entity.StartedOn)
        {
            return BadRequest("A vial can't be finished before the date it was started.");
        }

        await _vialRepository.FinishAsync(vialId, request.FinishedOn.Value, DateTime.UtcNow);
        return NoContent();
    }

    /// <summary>
    /// Undoes finishing a vial (e.g. one finished by mistake): it is active again, as it was, and
    /// its Finished event is removed from its history. 409 if it isn't finished, or if the user
    /// has another active vial of the medication.
    /// </summary>
    [HttpPost("{vialId:guid}/reopen")]
    public async Task<IActionResult> Reopen(Guid vialId)
    {
        var entity = await _vialRepository.GetByIdAsync(vialId, UserId);
        if (entity == null)
        {
            return NotFound();
        }
        if (entity.FinishedOn == null)
        {
            return Conflict("The vial is not finished.");
        }

        try
        {
            await _vialRepository.ReopenAsync(vialId);
        }
        catch (SqliteException e) when (VialRepository.IsActiveVialConflict(e))
        {
            return ActiveVialConflict(entity.MedicationName);
        }
        return NoContent();
    }

    /// <summary>
    /// Sets whether a vial is ineffective (so its doses are left out of the estimated levels and
    /// charts). Works on active and finished vials; nothing else about the vial changes.
    /// </summary>
    [HttpPut("{vialId:guid}/ineffective")]
    public async Task<IActionResult> SetIneffective(Guid vialId, [FromBody] UpdateVialIneffectiveRequest request)
    {
        var updated = await _vialRepository.SetIneffectiveAsync(vialId, UserId, request.Ineffective!.Value);
        return updated ? NoContent() : NotFound();
    }

    private ObjectResult ActiveVialConflict(string medicationName) =>
        Conflict($"There is already an active vial of {medicationName}; finish it first.");

    internal static VialRecord ToRecord(VialEntity entity) => new(
        entity.VialId, entity.UserId, entity.MedicationName, entity.InitialAmountMg, entity.InitialVolumeMl,
        entity.StartedOn, entity.FinishedOn, entity.RemainingMg, entity.Notes, entity.Description, entity.Ineffective);

    internal static VialEventRecord ToRecord(VialEventEntity entity) => new(
        entity.VialEventId, entity.VialId, entity.EventType, entity.OccurredAt, entity.DoseId, entity.AmountMg,
        entity.InitialAmountMg, entity.InitialVolumeMl, entity.StartedOn, entity.Notes, entity.FinishedOn, entity.Description);

    // A blank note or description is none, so the returned vial matches what is stored.
    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
