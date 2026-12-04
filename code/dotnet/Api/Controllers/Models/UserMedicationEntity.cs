namespace Api.Controllers.Models;

/// <summary>A user's settings for one medication.</summary>
public class UserMedicationEntity
{
    public UserMedicationEntity()
    {
    }

    public UserMedicationEntity(string userId, int medicationId, int? dosingIntervalDays)
    {
        UserId = userId;
        MedicationId = medicationId;
        DosingIntervalDays = dosingIntervalDays;
    }

    public string UserId { get; init; } = null!;

    public int MedicationId { get; init; }

    /// <summary>The user's override in whole days, or null to use the medication's default.</summary>
    public int? DosingIntervalDays { get; set; }

    /// <summary>When the user paused the medication (UTC), or null when it is not paused.</summary>
    public DateTime? PausedAt { get; set; }

    /// <summary>The medication's name, filled in by the repository when read; not written.</summary>
    public string MedicationName { get; set; } = "";
}
