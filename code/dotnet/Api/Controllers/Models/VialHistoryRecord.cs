namespace Api.Controllers.Models;

/// <summary>A vial with its history: Started first, then the other events in the order they occurred.</summary>
public record VialHistoryRecord(VialRecord Vial, IReadOnlyList<VialEventRecord> Events);
