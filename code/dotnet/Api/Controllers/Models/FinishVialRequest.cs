using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models;

/// <summary>
/// Marks a vial finished on a calendar date, sent by the client so it is the user's local date.
/// Nullable only so that leaving it out is a 400 rather than a default date.
/// </summary>
public record FinishVialRequest([Required] DateOnly? FinishedOn);
