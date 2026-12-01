namespace Api.Controllers.Models;

/// <summary>
/// A vial as the API returns it. FinishedOn is null while the vial is active. RemainingMg is
/// optional only so backups taken before it existed still restore (as full vials).
/// </summary>
public record VialRecord(
    Guid VialId,
    string UserId,
    string MedicationName,
    decimal InitialAmountMg,
    decimal InitialVolumeMl,
    DateOnly StartedOn,
    DateOnly? FinishedOn = null,
    decimal? RemainingMg = null);
