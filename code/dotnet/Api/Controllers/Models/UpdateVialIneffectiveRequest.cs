using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models;

/// <summary>
/// Sets whether a vial is ineffective, so doses drawn from it are left out of the estimated
/// levels and charts. Ineffective is nullable only so that leaving it out is a 400.
/// </summary>
public record UpdateVialIneffectiveRequest([Required] bool? Ineffective);
