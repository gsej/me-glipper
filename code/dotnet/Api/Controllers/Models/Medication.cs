namespace Api.Controllers.Models;

public record Medication(
    int MedicationId,
    string Name,
    double DefaultDosingIntervalDays,
    int? DosingIntervalDays,
    double HalfLifeHours,
    double Bioavailability,
    double TmaxHours,
    string ChartColor,
    DateTime? PausedAt = null);
