using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models;

/// <summary>
/// Starts a new vial of a medication: its contents (both amounts must be greater than 0) and
/// the date it was started. StartedOn is nullable only so that leaving it out is a 400 rather
/// than a default date. Notes is an optional free-text note (e.g. where the vial came from);
/// Description is an optional free-text description to help identify the vial (need not be unique).
/// </summary>
public record StartVialRequest(
    [Required] string? MedicationName,
    [Range(0, double.MaxValue, MinimumIsExclusive = true)] decimal InitialAmountMg,
    [Range(0, double.MaxValue, MinimumIsExclusive = true)] decimal InitialVolumeMl,
    [Required] DateOnly? StartedOn,
    [MaxLength(200)] string? Notes = null,
    [MaxLength(200)] string? Description = null);
