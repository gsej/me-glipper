namespace Api.Controllers.Models;

/// <summary>
/// A full-database snapshot: all users, dose records (including soft-deleted), vials (active
/// and finished), per-user medication settings and vial history. Vials, medication settings and
/// vial events are optional on restore; a backup without a section restores with none.
/// </summary>
public record Backup(
    IEnumerable<User>? Users,
    IEnumerable<DoseRecord>? DoseRecords,
    IEnumerable<VialRecord>? Vials = null,
    IEnumerable<UserMedicationRecord>? UserMedications = null,
    IEnumerable<VialEventRecord>? VialEvents = null);
