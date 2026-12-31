namespace Api.Controllers.Models;

/// <summary>One change to a vial, as the API returns it (in history and backups).</summary>
public record VialEventRecord(
    long VialEventId,
    Guid VialId,
    string EventType,
    DateTime OccurredAt,
    Guid? DoseId = null,
    decimal? AmountMg = null,
    decimal? InitialAmountMg = null,
    decimal? InitialVolumeMl = null,
    DateOnly? StartedOn = null,
    string? Notes = null,
    DateOnly? FinishedOn = null,
    string? Description = null);
