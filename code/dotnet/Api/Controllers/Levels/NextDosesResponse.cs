namespace Api.Controllers.Levels;

/// <summary>
/// When the next dose of each currently-taken medication is due. Paused medications are included,
/// with PausedAt set, so the client decides whether to show them.
/// </summary>
public record NextDosesResponse(IEnumerable<NextDose> NextDoses);

public record NextDose(
    string MedicationName,
    double IntervalDays,
    DateTime LastTakenAt,
    double LastDoseAmountMg,
    DateTime NextDueAt,
    DateTime? PausedAt = null);
