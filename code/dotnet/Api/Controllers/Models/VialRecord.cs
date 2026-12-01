namespace Api.Controllers.Models;

/// <summary>A vial as the API returns it. FinishedOn is null while the vial is active.</summary>
public record VialRecord(
    Guid VialId,
    string UserId,
    string MedicationName,
    decimal InitialAmountMg,
    decimal InitialVolumeMl,
    DateOnly StartedOn,
    DateOnly? FinishedOn = null);
