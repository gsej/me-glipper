namespace Api.Controllers.Models;

/// <summary>The kinds of change recorded in a vial's history (stored as their names).</summary>
public static class VialEventTypes
{
    public const string Started = "Started";
    public const string DoseDrawn = "DoseDrawn";
    public const string RemainingSet = "RemainingSet";
    public const string Corrected = "Corrected";
    public const string Finished = "Finished";
}

/// <summary>
/// One change to a vial, as recorded in its history. Which of the optional values are set depends
/// on <see cref="EventType"/> (see the 0010_AddVialEvents migration).
/// </summary>
public class VialEventEntity
{
    /// <summary>Assigned by the database when the event is inserted.</summary>
    public long VialEventId { get; set; }

    public Guid VialId { get; init; }

    public string EventType { get; init; } = null!;

    /// <summary>UTC: the dose's taken-at time for DoseDrawn, else when the change was recorded.</summary>
    public DateTime OccurredAt { get; init; }

    public Guid? DoseId { get; init; }

    /// <summary>The dose for DoseDrawn; the new remaining amount for RemainingSet.</summary>
    public decimal? AmountMg { get; init; }

    public decimal? InitialAmountMg { get; init; }

    public decimal? InitialVolumeMl { get; init; }

    public DateOnly? StartedOn { get; init; }

    public string? Notes { get; init; }

    public string? Description { get; init; }

    public DateOnly? FinishedOn { get; init; }
}
