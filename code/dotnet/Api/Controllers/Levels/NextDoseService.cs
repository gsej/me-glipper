using Api.DataAccess;

namespace Api.Controllers.Levels;

/// <summary>
/// When the next dose of each medication a user is currently taking is due (last dose + their
/// dosing interval). Used by GET /api/levels/next-doses and the daily reminders.
/// </summary>
public class NextDoseService
{
    private readonly DoseRepository _doseRepository;
    private readonly MedicationRepository _medicationRepository;
    private readonly UserMedicationRepository _userMedicationRepository;

    public NextDoseService(
        DoseRepository doseRepository,
        MedicationRepository medicationRepository,
        UserMedicationRepository userMedicationRepository)
    {
        _doseRepository = doseRepository;
        _medicationRepository = medicationRepository;
        _userMedicationRepository = userMedicationRepository;
    }

    /// <summary>
    /// Only medications currently being taken are included: never-taken ones, and ones whose next
    /// dose was due more than <see cref="NextDoseRules.NotCurrentAfterOverdue"/> before
    /// <paramref name="nowUtc"/>, are left out. Paused medications are included, with their PausedAt.
    /// </summary>
    public async Task<IReadOnlyList<NextDose>> GetNextDosesAsync(string userId, DateTime nowUtc)
    {
        var entities = await _doseRepository.GetAllAsync(userId);
        var medications = await _medicationRepository.GetAllAsync();
        var settings = (await _userMedicationRepository.GetAllAsync(userId))
            .ToDictionary(s => s.MedicationId);

        var nextDoses = new List<NextDose>();
        foreach (var medication in medications)
        {
            var last = entities
                .Where(e => e.MedicationId == medication.MedicationId)
                .MaxBy(e => e.TakenAt);
            if (last is null)
                continue;

            settings.TryGetValue(medication.MedicationId, out var setting);
            var intervalDays = (double?)setting?.DosingIntervalDays ?? medication.DefaultDosingIntervalDays;
            var nextDueAt = NextDoseRules.NextDueAt(last.TakenAt, intervalDays);
            if (!NextDoseRules.IsCurrent(nextDueAt, nowUtc))
                continue;

            nextDoses.Add(new NextDose(
                medication.Name,
                intervalDays,
                last.TakenAt,
                (double)last.DoseAmountMg,
                nextDueAt,
                setting?.PausedAt));
        }

        return nextDoses;
    }
}
