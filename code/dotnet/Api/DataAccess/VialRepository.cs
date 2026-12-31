using System.Globalization;
using Api.Controllers.Models;
using Microsoft.Data.Sqlite;

namespace Api.DataAccess;

/// <summary>
/// Each user's vials of each medication: any number over time, but at most one active
/// (unfinished) one per user and medication, which a unique index enforces.
/// </summary>
public class VialRepository
{
    // Joins Medications so each vial comes back with its medication's name.
    private const string SelectVials =
        "SELECT v.VialId, v.UserId, v.MedicationId, m.Name, v.InitialAmountMg, v.InitialVolumeMl, v.StartedOn, " +
        "v.FinishedOn, v.RemainingMg, v.Notes, v.Description, v.Ineffective FROM Vials v JOIN Medications m ON m.MedicationId = v.MedicationId";

    // StartedOn and FinishedOn are calendar dates, stored without a time or timezone.
    private const string DateFormat = "yyyy-MM-dd";

    private readonly string _connectionString;

    public VialRepository(string connectionString)
    {
        _connectionString = ConnectionStrings.WithForeignKeys(connectionString);
    }

    /// <summary>A user's active vials, in medication display order.</summary>
    public async Task<IReadOnlyList<VialEntity>> GetActiveAsync(string userId)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText =
            $"{SelectVials} WHERE v.UserId = $userId AND v.FinishedOn IS NULL ORDER BY m.DisplayOrder";
        command.Parameters.AddWithValue("$userId", userId);
        return await ReadAllAsync(command);
    }

    /// <summary>
    /// A user's vials, active and finished: the active ones first (in medication display order),
    /// then the finished ones, most recently started first.
    /// </summary>
    public async Task<IReadOnlyList<VialEntity>> GetForUserAsync(string userId)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText =
            $"{SelectVials} WHERE v.UserId = $userId " +
            "ORDER BY v.FinishedOn IS NOT NULL, " +
            "CASE WHEN v.FinishedOn IS NULL THEN m.DisplayOrder END, v.StartedOn DESC, v.FinishedOn DESC";
        command.Parameters.AddWithValue("$userId", userId);
        return await ReadAllAsync(command);
    }

    /// <summary>Every user's vials, active and finished (for backup).</summary>
    public async Task<IReadOnlyList<VialEntity>> GetAllAsync()
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = $"{SelectVials} ORDER BY v.UserId, m.DisplayOrder, v.StartedOn";
        return await ReadAllAsync(command);
    }

    /// <summary>One of a user's vials, or null if there is no such vial or it is another user's.</summary>
    public async Task<VialEntity?> GetByIdAsync(Guid vialId, string userId)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = $"{SelectVials} WHERE v.VialId = $vialId AND v.UserId = $userId";
        command.Parameters.AddWithValue("$vialId", vialId.ToString());
        command.Parameters.AddWithValue("$userId", userId);
        return (await ReadAllAsync(command)).SingleOrDefault();
    }

    /// <summary>
    /// Inserts a vial as it is, with no history (e.g. on restore, where its events are restored
    /// separately). Throws <see cref="SqliteException"/> if it is active and the user already
    /// has an active vial of the same medication (see <see cref="IsActiveVialConflict"/>).
    /// </summary>
    public async Task AddAsync(VialEntity entity)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        await InsertAsync(connection, null, entity);
    }

    /// <summary>
    /// Starts a vial: inserts it and records a Started event, in one transaction. Throws
    /// <see cref="SqliteException"/> like <see cref="AddAsync"/>.
    /// </summary>
    public async Task StartAsync(VialEntity entity, DateTime occurredAt)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction(deferred: false);
        await InsertAsync(connection, transaction, entity);
        await VialEventRepository.InsertAsync(connection, transaction, new VialEventEntity
        {
            VialId = entity.VialId,
            EventType = VialEventTypes.Started,
            OccurredAt = occurredAt,
            InitialAmountMg = entity.InitialAmountMg,
            InitialVolumeMl = entity.InitialVolumeMl,
            StartedOn = entity.StartedOn,
            Notes = entity.Notes,
            Description = entity.Description,
        });
        transaction.Commit();
    }

    private static async Task InsertAsync(SqliteConnection connection, SqliteTransaction? transaction, VialEntity entity)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO Vials (VialId, UserId, MedicationId, InitialAmountMg, InitialVolumeMl, StartedOn, FinishedOn, RemainingMg, Notes, Description, Ineffective) " +
            "VALUES ($vialId, $userId, $medicationId, $initialAmountMg, $initialVolumeMl, $startedOn, $finishedOn, $remainingMg, $notes, $description, $ineffective)";
        command.Parameters.AddWithValue("$vialId", entity.VialId.ToString());
        command.Parameters.AddWithValue("$userId", entity.UserId);
        command.Parameters.AddWithValue("$medicationId", entity.MedicationId);
        command.Parameters.AddWithValue("$initialAmountMg", FormatDecimal(entity.InitialAmountMg));
        command.Parameters.AddWithValue("$initialVolumeMl", FormatDecimal(entity.InitialVolumeMl));
        command.Parameters.AddWithValue("$startedOn", FormatDate(entity.StartedOn));
        command.Parameters.AddWithValue("$finishedOn", entity.FinishedOn is { } finishedOn ? FormatDate(finishedOn) : DBNull.Value);
        command.Parameters.AddWithValue("$remainingMg", FormatDecimal(entity.RemainingMg));
        command.Parameters.AddWithValue("$notes", NullIfBlank(entity.Notes));
        command.Parameters.AddWithValue("$description", NullIfBlank(entity.Description));
        command.Parameters.AddWithValue("$ineffective", entity.Ineffective ? 1 : 0);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Marks one of a user's vials ineffective or effective, changing nothing else.
    /// Returns false if there is no such vial or it is another user's.
    /// </summary>
    public async Task<bool> SetIneffectiveAsync(Guid vialId, string userId, bool ineffective)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE Vials SET Ineffective = $ineffective WHERE VialId = $vialId AND UserId = $userId";
        command.Parameters.AddWithValue("$ineffective", ineffective ? 1 : 0);
        command.Parameters.AddWithValue("$vialId", vialId.ToString());
        command.Parameters.AddWithValue("$userId", userId);
        return await command.ExecuteNonQueryAsync() > 0;
    }

    /// <summary>
    /// Corrects a vial's contents, start date, remaining amount, note and description (its medication and user
    /// don't change), recording the given events in the same transaction.
    /// </summary>
    public async Task UpdateAsync(VialEntity entity, IEnumerable<VialEventEntity>? events = null)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction(deferred: false);
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "UPDATE Vials SET InitialAmountMg = $initialAmountMg, InitialVolumeMl = $initialVolumeMl, " +
            "StartedOn = $startedOn, RemainingMg = $remainingMg, Notes = $notes, Description = $description WHERE VialId = $vialId";
        command.Parameters.AddWithValue("$vialId", entity.VialId.ToString());
        command.Parameters.AddWithValue("$initialAmountMg", FormatDecimal(entity.InitialAmountMg));
        command.Parameters.AddWithValue("$initialVolumeMl", FormatDecimal(entity.InitialVolumeMl));
        command.Parameters.AddWithValue("$startedOn", FormatDate(entity.StartedOn));
        command.Parameters.AddWithValue("$remainingMg", FormatDecimal(entity.RemainingMg));
        command.Parameters.AddWithValue("$notes", NullIfBlank(entity.Notes));
        command.Parameters.AddWithValue("$description", NullIfBlank(entity.Description));
        await command.ExecuteNonQueryAsync();
        foreach (var vialEvent in events ?? [])
        {
            await VialEventRepository.InsertAsync(connection, transaction, vialEvent);
        }
        transaction.Commit();
    }

    /// <summary>
    /// Marks a vial finished on the given date, so it is no longer the active one, and records a
    /// Finished event (occurring now unless <paramref name="occurredAt"/> is given), in one transaction.
    /// </summary>
    public async Task FinishAsync(Guid vialId, DateOnly finishedOn, DateTime? occurredAt = null)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction(deferred: false);
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE Vials SET FinishedOn = $finishedOn WHERE VialId = $vialId";
        command.Parameters.AddWithValue("$vialId", vialId.ToString());
        command.Parameters.AddWithValue("$finishedOn", FormatDate(finishedOn));
        if (await command.ExecuteNonQueryAsync() > 0)
        {
            await VialEventRepository.InsertAsync(connection, transaction, new VialEventEntity
            {
                VialId = vialId,
                EventType = VialEventTypes.Finished,
                OccurredAt = occurredAt ?? DateTime.UtcNow,
                FinishedOn = finishedOn,
            });
        }
        transaction.Commit();
    }

    /// <summary>
    /// Makes a finished vial active again and removes its Finished event, in one transaction, as
    /// if it had never been finished. Throws <see cref="SqliteException"/> if the user already has
    /// an active vial of the same medication (see <see cref="IsActiveVialConflict"/>).
    /// </summary>
    public async Task ReopenAsync(Guid vialId)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction(deferred: false);
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE Vials SET FinishedOn = NULL WHERE VialId = $vialId";
        command.Parameters.AddWithValue("$vialId", vialId.ToString());
        await command.ExecuteNonQueryAsync();
        await VialEventRepository.DeleteFinishedAsync(connection, transaction, vialId);
        transaction.Commit();
    }

    public async Task HardDeleteAsync(VialEntity entity)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Vials WHERE VialId = $vialId";
        command.Parameters.AddWithValue("$vialId", entity.VialId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>True if the exception is the one-active-vial-per-user-and-medication index rejecting an insert or update.</summary>
    public static bool IsActiveVialConflict(SqliteException exception) =>
        exception.SqliteErrorCode == 19 /* SQLITE_CONSTRAINT */ &&
        exception.Message.Contains("Vials.UserId, Vials.MedicationId", StringComparison.Ordinal);

    // A blank note or description is stored as none.
    private static object NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? DBNull.Value : text;

    private static string FormatDecimal(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string FormatDate(DateOnly value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static DateOnly ParseDate(string value) => DateOnly.ParseExact(value, DateFormat, CultureInfo.InvariantCulture);

    private static async Task<IReadOnlyList<VialEntity>> ReadAllAsync(SqliteCommand command)
    {
        var results = new List<VialEntity>();
        using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new VialEntity(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetInt32(2),
                decimal.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
                decimal.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
                ParseDate(reader.GetString(6)),
                reader.IsDBNull(7) ? null : ParseDate(reader.GetString(7)),
                decimal.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.GetInt32(11) != 0)
            {
                MedicationName = reader.GetString(3),
            });
        }
        return results;
    }
}
