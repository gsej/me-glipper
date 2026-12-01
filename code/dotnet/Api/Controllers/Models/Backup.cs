namespace Api.Controllers.Models;

/// <summary>
/// A full-database snapshot: all users, dose records (including soft-deleted), vials (active
/// and finished) and per-user medication settings. Vials and medication settings are optional
/// on restore, so backups taken before those sections existed still restore (with none).
/// </summary>
public record Backup(
    IEnumerable<User>? Users,
    IEnumerable<DoseRecord>? DoseRecords,
    IEnumerable<VialRecord>? Vials = null,
    IEnumerable<UserMedicationRecord>? UserMedications = null);
