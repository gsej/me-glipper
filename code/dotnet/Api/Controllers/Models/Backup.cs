namespace Api.Controllers.Models;

/// <summary>
/// A full-database snapshot: all users, dose records (including soft-deleted), vials (active
/// and finished), per-user medication settings, vial history and "manages" relationships. Vials,
/// medication settings and vial events are optional on restore; a backup without a section
/// restores with none. <paramref name="Manages"/> is the exception: a backup from before
/// relationships existed keeps the current ones.
/// </summary>
public record Backup(
    IEnumerable<User>? Users,
    IEnumerable<DoseRecord>? DoseRecords,
    IEnumerable<VialRecord>? Vials = null,
    IEnumerable<UserMedicationRecord>? UserMedications = null,
    IEnumerable<VialEventRecord>? VialEvents = null,
    IEnumerable<ManagesRecord>? Manages = null);
