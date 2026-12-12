namespace Api.Controllers.Models;

/// <summary>One "manages" relationship: <paramref name="ManagerUserId"/> manages <paramref name="ManagedUserId"/>.</summary>
public record ManagesRecord(string ManagerUserId, string ManagedUserId);
