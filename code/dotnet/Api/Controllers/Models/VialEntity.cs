namespace Api.Controllers.Models;

/// <summary>A user's vial of one medication: active until it is finished.</summary>
public class VialEntity
{
    public VialEntity()
    {
    }

    public VialEntity(Guid vialId, string userId, int medicationId, decimal initialAmountMg, decimal initialVolumeMl, DateOnly startedOn, DateOnly? finishedOn = null,
        decimal? remainingMg = null, string? notes = null, string? description = null, bool ineffective = false)
    {
        VialId = vialId;
        UserId = userId;
        MedicationId = medicationId;
        InitialAmountMg = initialAmountMg;
        InitialVolumeMl = initialVolumeMl;
        StartedOn = startedOn;
        FinishedOn = finishedOn;
        // A new vial is full.
        RemainingMg = remainingMg ?? initialAmountMg;
        Notes = notes;
        Description = description;
        Ineffective = ineffective;
    }

    public Guid VialId { get; init; }

    public string UserId { get; init; } = null!;

    public int MedicationId { get; init; }

    /// <summary>
    /// The medication's name, as stored in Medications. Filled in by the repository when a vial
    /// is read; not written (vials refer to their medication by <see cref="MedicationId"/>).
    /// </summary>
    public string MedicationName { get; set; } = "";

    /// <summary>How much medication the vial was made up with, in mg.</summary>
    public decimal InitialAmountMg { get; set; }

    /// <summary>How much liquid the vial was made up with, in ml.</summary>
    public decimal InitialVolumeMl { get; set; }

    /// <summary>The calendar date the vial was started (no time or timezone).</summary>
    public DateOnly StartedOn { get; set; }

    /// <summary>The calendar date the vial was finished, or null while it is active.</summary>
    public DateOnly? FinishedOn { get; set; }

    /// <summary>
    /// How much medication is left, in mg: reduced by each dose drawn from the vial, and editable
    /// by hand. May be negative if more has been recorded than the vial was made up with.
    /// </summary>
    public decimal RemainingMg { get; set; }

    /// <summary>An optional free-text note (e.g. where the vial came from), or null.</summary>
    public string? Notes { get; set; }

    /// <summary>
    /// An optional free-text description to help identify the vial (e.g. "Blue Pep Pen"), or
    /// null. Need not be unique.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// True when the vial had no effect: doses drawn from it are left out of the estimated
    /// levels and charts.
    /// </summary>
    public bool Ineffective { get; set; }
}
