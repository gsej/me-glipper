using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models;

/// <summary>A positive whole-day override, or null to use the medication's default interval.</summary>
public record UpdateDosingIntervalRequest(
    [Range(1, int.MaxValue)] int? DosingIntervalDays);
