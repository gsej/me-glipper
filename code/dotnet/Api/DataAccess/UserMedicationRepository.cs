using Api.Controllers.Models;
using Microsoft.Data.Sqlite;

namespace Api.DataAccess;

/// <summary>Per-user medication settings (at most one row per user and medication).</summary>
public class UserMedicationRepository
{
    private const string SelectUserMedications =
        "SELECT um.UserId, um.MedicationId, m.Name, um.DosingIntervalDays " +
        "FROM UserMedications um JOIN Medications m ON m.MedicationId = um.MedicationId";

    private readonly string _connectionString;

    public UserMedicationRepository(string connectionString)
    {
        _connectionString = ConnectionStrings.WithForeignKeys(connectionString);
    }

    /// <summary>A user's medication settings, in medication display order.</summary>
    public async Task<IReadOnlyList<UserMedicationEntity>> GetAllAsync(string userId)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = $"{SelectUserMedications} WHERE um.UserId = $userId ORDER BY m.DisplayOrder";
        command.Parameters.AddWithValue("$userId", userId);
        return await ReadAllAsync(command);
    }

    /// <summary>Every user's medication settings (for backup).</summary>
    public async Task<IReadOnlyList<UserMedicationEntity>> GetAllAsync()
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = $"{SelectUserMedications} ORDER BY um.UserId, m.DisplayOrder";
        return await ReadAllAsync(command);
    }

    /// <summary>
    /// Saves the user's settings for a medication. A null interval is stored explicitly and means
    /// that the medication's default should be used.
    /// </summary>
    public async Task UpsertAsync(UserMedicationEntity entity)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO UserMedications (UserId, MedicationId, DosingIntervalDays) " +
            "VALUES ($userId, $medicationId, $dosingIntervalDays) " +
            "ON CONFLICT (UserId, MedicationId) DO UPDATE SET " +
            "DosingIntervalDays = excluded.DosingIntervalDays";
        command.Parameters.AddWithValue("$userId", entity.UserId);
        command.Parameters.AddWithValue("$medicationId", entity.MedicationId);
        command.Parameters.AddWithValue("$dosingIntervalDays", (object?)entity.DosingIntervalDays ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    public async Task HardDeleteAsync(UserMedicationEntity entity)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText =
            "DELETE FROM UserMedications WHERE UserId = $userId AND MedicationId = $medicationId";
        command.Parameters.AddWithValue("$userId", entity.UserId);
        command.Parameters.AddWithValue("$medicationId", entity.MedicationId);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<IReadOnlyList<UserMedicationEntity>> ReadAllAsync(SqliteCommand command)
    {
        var results = new List<UserMedicationEntity>();
        using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new UserMedicationEntity(
                reader.GetString(0),
                reader.GetInt32(1),
                reader.IsDBNull(3) ? null : reader.GetInt32(3))
            {
                MedicationName = reader.GetString(2),
            });
        }
        return results;
    }
}
