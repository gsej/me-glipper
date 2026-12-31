namespace Api.Controllers.Models;

/// <summary>
/// A vial as the API returns it. FinishedOn is null while the vial is active. RemainingMg is
/// optional only so backups taken before it existed still restore (as full vials); Notes and
/// Description are likewise optional for older backups.
/// </summary>
public record VialRecord(
    Guid VialId,
    string UserId,
    string MedicationName,
    decimal InitialAmountMg,
    decimal InitialVolumeMl,
    DateOnly StartedOn,
    DateOnly? FinishedOn = null,
    decimal? RemainingMg = null,
    string? Notes = null,
    string? Description = null,
    bool Ineffective = false);
