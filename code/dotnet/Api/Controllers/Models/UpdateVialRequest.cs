using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models;

/// <summary>
/// Corrects a vial: its contents (both amounts must be greater than 0), the date it was
/// started and how much medication is left (0 or more; e.g. after a spillage). Correcting the
/// contents does not change the remaining amount. Notes is an optional free-text note; leaving
/// it out clears it.
/// StartedOn and RemainingMg are nullable only so that leaving them out is a 400 rather than a
/// default value.
/// </summary>
public record UpdateVialRequest(
    [Range(0, double.MaxValue, MinimumIsExclusive = true)] decimal InitialAmountMg,
    [Range(0, double.MaxValue, MinimumIsExclusive = true)] decimal InitialVolumeMl,
    [Required] DateOnly? StartedOn,
    [Required, Range(0, double.MaxValue)] decimal? RemainingMg,
    [MaxLength(200)] string? Notes = null);
