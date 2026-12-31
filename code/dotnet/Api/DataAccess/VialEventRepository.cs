using System.Globalization;
using Api.Controllers.Models;
using Microsoft.Data.Sqlite;

namespace Api.DataAccess;

/// <summary>
/// Each vial's history: the changes made to it. Events are written (and, for a deleted dose or
/// a reopened vial, deleted) by <see cref="VialRepository"/> and <see cref="DoseRepository"/> in the same
/// transaction as the change (through <see cref="InsertAsync"/>); this class reads them, and
/// restores and wipes them for backups.
/// </summary>
public class VialEventRepository
{
    private const string SelectEvents =
        "SELECT e.VialEventId, e.VialId, e.EventType, e.OccurredAt, e.DoseId, e.AmountMg, " +
        "e.InitialAmountMg, e.InitialVolumeMl, e.StartedOn, e.Notes, e.FinishedOn, e.Description " +
        "FROM VialEvents e";

    // Started always comes first; everything else is in the order it occurred.
    private const string HistoryOrder =
        "CASE e.EventType WHEN 'Started' THEN 0 ELSE 1 END, e.OccurredAt, e.VialEventId";

    private const string DateFormat = "yyyy-MM-dd";

    private readonly string _connectionString;

    public VialEventRepository(string connectionString)
    {
        _connectionString = ConnectionStrings.WithForeignKeys(connectionString);
    }

    /// <summary>The events of all a user's vials, in history order within each vial.</summary>
    public async Task<IReadOnlyList<VialEventEntity>> GetForUserAsync(string userId)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText =
            $"{SelectEvents} JOIN Vials v ON v.VialId = e.VialId WHERE v.UserId = $userId ORDER BY e.VialId, {HistoryOrder}";
        command.Parameters.AddWithValue("$userId", userId);
        return await ReadAllAsync(command);
    }

    /// <summary>Every event (for backup).</summary>
    public async Task<IReadOnlyList<VialEventEntity>> GetAllAsync()
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = $"{SelectEvents} ORDER BY e.VialEventId";
        return await ReadAllAsync(command);
    }

    /// <summary>Inserts an event as it is, keeping its id (on restore).</summary>
    public async Task AddAsync(VialEventEntity entity)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        await InsertAsync(connection, null, entity, keepId: true);
    }

    /// <summary>Deletes every event (on restore, before the vials and doses they refer to).</summary>
    public async Task DeleteAllAsync()
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM VialEvents";
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Inserts an event on the caller's connection and transaction, so it is written together with
    /// the change it records. The database assigns the id unless <paramref name="keepId"/>.
    /// </summary>
    internal static async Task InsertAsync(
        SqliteConnection connection, SqliteTransaction? transaction, VialEventEntity entity, bool keepId = false)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO VialEvents (VialEventId, VialId, EventType, OccurredAt, DoseId, AmountMg, " +
            "InitialAmountMg, InitialVolumeMl, StartedOn, Notes, FinishedOn, Description) " +
            "VALUES ($vialEventId, $vialId, $eventType, $occurredAt, $doseId, $amountMg, " +
            "$initialAmountMg, $initialVolumeMl, $startedOn, $notes, $finishedOn, $description)";
        command.Parameters.AddWithValue("$vialEventId", keepId ? entity.VialEventId : DBNull.Value);
        command.Parameters.AddWithValue("$vialId", entity.VialId.ToString());
        command.Parameters.AddWithValue("$eventType", entity.EventType);
        command.Parameters.AddWithValue("$occurredAt", ToUtc(entity.OccurredAt).ToString("O"));
        command.Parameters.AddWithValue("$doseId", entity.DoseId is { } doseId ? doseId.ToString() : DBNull.Value);
        command.Parameters.AddWithValue("$amountMg", Decimal(entity.AmountMg));
        command.Parameters.AddWithValue("$initialAmountMg", Decimal(entity.InitialAmountMg));
        command.Parameters.AddWithValue("$initialVolumeMl", Decimal(entity.InitialVolumeMl));
        command.Parameters.AddWithValue("$startedOn", Date(entity.StartedOn));
        command.Parameters.AddWithValue("$notes", (object?)entity.Notes ?? DBNull.Value);
        command.Parameters.AddWithValue("$finishedOn", Date(entity.FinishedOn));
        command.Parameters.AddWithValue("$description", (object?)entity.Description ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Removes a dose's DoseDrawn event on the caller's transaction (when the dose is deleted).</summary>
    internal static async Task DeleteDoseDrawnAsync(SqliteConnection connection, SqliteTransaction transaction, Guid doseId)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM VialEvents WHERE DoseId = $doseId AND EventType = 'DoseDrawn'";
        command.Parameters.AddWithValue("$doseId", doseId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Removes a vial's Finished event on the caller's transaction (when the vial is reopened).</summary>
    internal static async Task DeleteFinishedAsync(SqliteConnection connection, SqliteTransaction transaction, Guid vialId)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM VialEvents WHERE VialId = $vialId AND EventType = 'Finished'";
        command.Parameters.AddWithValue("$vialId", vialId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private static object Decimal(decimal? value) =>
        value is { } v ? v.ToString(CultureInfo.InvariantCulture) : DBNull.Value;

    private static object Date(DateOnly? value) =>
        value is { } v ? v.ToString(DateFormat, CultureInfo.InvariantCulture) : DBNull.Value;

    private static DateTime ToUtc(DateTime date) => date.Kind switch
    {
        DateTimeKind.Utc => date,
        DateTimeKind.Local => date.ToUniversalTime(),
        _ => DateTime.SpecifyKind(date, DateTimeKind.Utc),
    };

    private static async Task<IReadOnlyList<VialEventEntity>> ReadAllAsync(SqliteCommand command)
    {
        var results = new List<VialEventEntity>();
        using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new VialEventEntity
            {
                VialEventId = reader.GetInt64(0),
                VialId = Guid.Parse(reader.GetString(1)),
                EventType = reader.GetString(2),
                OccurredAt = ToUtc(DateTime.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)),
                DoseId = reader.IsDBNull(4) ? null : Guid.Parse(reader.GetString(4)),
                AmountMg = ReadDecimal(reader, 5),
                InitialAmountMg = ReadDecimal(reader, 6),
                InitialVolumeMl = ReadDecimal(reader, 7),
                StartedOn = ReadDate(reader, 8),
                Notes = reader.IsDBNull(9) ? null : reader.GetString(9),
                FinishedOn = ReadDate(reader, 10),
                Description = reader.IsDBNull(11) ? null : reader.GetString(11),
            });
        }
        return results;
    }

    private static decimal? ReadDecimal(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : decimal.Parse(reader.GetString(ordinal), CultureInfo.InvariantCulture);

    private static DateOnly? ReadDate(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : DateOnly.ParseExact(reader.GetString(ordinal), DateFormat, CultureInfo.InvariantCulture);
}
