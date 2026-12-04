namespace Api.Controllers.Models;

/// <summary>A user's medication settings, using the medication's name for backup/restore.</summary>
public record UserMedicationRecord(
    string UserId,
    string MedicationName,
    int? DosingIntervalDays,
    DateTime? PausedAt = null);
