using System.Globalization;
using Api.Controllers.Models;
using Microsoft.Data.Sqlite;

namespace Api.DataAccess
{
    public class DoseRepository
    {
        // Joins Medications so each dose comes back with its medication's name.
        private const string SelectDoses =
            "SELECT d.DoseId, d.UserId, d.TakenAt, d.MedicationId, m.Name, d.DoseAmountMg, d.Deleted, d.Notes, d.VialId " +
            "FROM Doses d JOIN Medications m ON m.MedicationId = d.MedicationId";

        private readonly string _connectionString;

        public DoseRepository(string connectionString)
        {
            _connectionString = ConnectionStrings.WithForeignKeys(connectionString);
        }

        /// <summary>
        /// Gets all undeleted dose entries for a specific user.
        /// </summary>
        public async Task<IEnumerable<DoseEntity>> GetAllAsync(string userId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = $"{SelectDoses} WHERE d.UserId = $userId AND d.Deleted = 0";
            command.Parameters.AddWithValue("$userId", userId);

            var results = new List<DoseEntity>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(ReadDoseEntity(reader));
            }
            return results;
        }

        /// <summary>
        /// Gets all dose entries.
        /// </summary>
        public async Task<IEnumerable<DoseEntity>> GetAllAsync()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = SelectDoses;

            var results = new List<DoseEntity>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(ReadDoseEntity(reader));
            }
            return results;
        }

        public async Task<DoseEntity?> GetByIdAsync(Guid doseId, string userId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = $"{SelectDoses} WHERE d.DoseId = $doseId AND d.UserId = $userId AND d.Deleted = 0";
            command.Parameters.AddWithValue("$doseId", doseId.ToString());
            command.Parameters.AddWithValue("$userId", userId);

            using var reader = await command.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return ReadDoseEntity(reader);
            }
            return null;
        }

        /// <summary>
        /// Inserts a dose as it is, including its <see cref="DoseEntity.VialId"/>, without touching
        /// the vial (e.g. on restore, where the vials' remaining amounts are restored as they were).
        /// </summary>
        public async Task AddAsync(DoseEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            await InsertAsync(connection, null, entity);
        }

        /// <summary>
        /// Inserts a new dose and, if it has a <see cref="DoseEntity.VialId"/>, subtracts its amount
        /// from that vial's remaining amount and records a DoseDrawn event at the dose's taken-at
        /// time, in one transaction.
        /// </summary>
        public async Task AddDrawingFromVialAsync(DoseEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            // An immediate transaction, so no other write can slip between reading the vial's
            // remaining amount and writing it back.
            using var transaction = connection.BeginTransaction(deferred: false);
            await InsertAsync(connection, transaction, entity);
            if (entity.VialId is { } vialId && await AdjustVialRemainingAsync(connection, transaction, vialId, -entity.DoseAmountMg))
            {
                await VialEventRepository.InsertAsync(connection, transaction, new VialEventEntity
                {
                    VialId = vialId,
                    EventType = VialEventTypes.DoseDrawn,
                    OccurredAt = entity.TakenAt,
                    DoseId = entity.DoseId,
                    AmountMg = entity.DoseAmountMg,
                });
            }
            transaction.Commit();
        }

        public async Task UpdateAsync(DoseEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "UPDATE Doses SET TakenAt = $takenAt, MedicationId = $medicationId, DoseAmountMg = $doseAmountMg, Deleted = $deleted, Notes = $notes WHERE DoseId = $doseId";
            command.Parameters.AddWithValue("$takenAt", ToUtc(entity.TakenAt).ToString("O"));
            command.Parameters.AddWithValue("$medicationId", entity.MedicationId);
            command.Parameters.AddWithValue("$doseAmountMg", entity.DoseAmountMg.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$deleted", entity.Deleted ? 1 : 0);
            command.Parameters.AddWithValue("$notes", (object?)NormaliseNotes(entity.Notes) ?? DBNull.Value);
            command.Parameters.AddWithValue("$doseId", entity.DoseId.ToString());
            await command.ExecuteNonQueryAsync();
        }

        public async Task HardDeleteAsync(DoseEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Doses WHERE DoseId = $doseId";
            command.Parameters.AddWithValue("$doseId", entity.DoseId.ToString());
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// Soft-deletes a dose, treating it as never taken: if it was drawn from a vial (active or
        /// finished), its amount goes back into that vial and its DoseDrawn event is removed from
        /// the vial's history, all in one transaction.
        /// </summary>
        public async Task DeleteAsync(DoseEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction(deferred: false);
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE Doses SET Deleted = 1 WHERE DoseId = $doseId";
            command.Parameters.AddWithValue("$doseId", entity.DoseId.ToString());
            await command.ExecuteNonQueryAsync();
            if (entity.VialId is { } vialId)
            {
                await AdjustVialRemainingAsync(connection, transaction, vialId, entity.DoseAmountMg);
                await VialEventRepository.DeleteDoseDrawnAsync(connection, transaction, entity.DoseId);
            }
            transaction.Commit();
            entity.Deleted = true;
        }

        private static async Task InsertAsync(SqliteConnection connection, SqliteTransaction? transaction, DoseEntity entity)
        {
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO Doses (DoseId, UserId, TakenAt, MedicationId, DoseAmountMg, Deleted, Notes, VialId) VALUES ($doseId, $userId, $takenAt, $medicationId, $doseAmountMg, $deleted, $notes, $vialId)";
            command.Parameters.AddWithValue("$doseId", entity.DoseId.ToString());
            command.Parameters.AddWithValue("$userId", entity.UserId);
            command.Parameters.AddWithValue("$takenAt", ToUtc(entity.TakenAt).ToString("O"));
            command.Parameters.AddWithValue("$medicationId", entity.MedicationId);
            command.Parameters.AddWithValue("$doseAmountMg", entity.DoseAmountMg.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$deleted", entity.Deleted ? 1 : 0);
            command.Parameters.AddWithValue("$notes", (object?)NormaliseNotes(entity.Notes) ?? DBNull.Value);
            command.Parameters.AddWithValue("$vialId", entity.VialId is { } vialId ? vialId.ToString() : DBNull.Value);
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// Adds <paramref name="deltaMg"/> (negative to subtract) to a vial's remaining amount.
        /// Returns false if there is no such vial, so nothing was changed.
        /// Done in C# rather than SQL so the amount stays an exact decimal (SQLite arithmetic on the
        /// stored text would use floating point). The result may be negative.
        /// </summary>
        private static async Task<bool> AdjustVialRemainingAsync(
            SqliteConnection connection, SqliteTransaction transaction, Guid vialId, decimal deltaMg)
        {
            var read = connection.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = "SELECT RemainingMg FROM Vials WHERE VialId = $vialId";
            read.Parameters.AddWithValue("$vialId", vialId.ToString());
            if (await read.ExecuteScalarAsync() is not string currentText)
            {
                return false;
            }
            var current = decimal.Parse(currentText, CultureInfo.InvariantCulture);

            var remaining = current + deltaMg;
            var write = connection.CreateCommand();
            write.Transaction = transaction;
            write.CommandText = "UPDATE Vials SET RemainingMg = $remainingMg WHERE VialId = $vialId";
            write.Parameters.AddWithValue("$remainingMg", remaining.ToString(CultureInfo.InvariantCulture));
            write.Parameters.AddWithValue("$vialId", vialId.ToString());
            await write.ExecuteNonQueryAsync();
            return true;
        }

        private static DoseEntity ReadDoseEntity(SqliteDataReader reader)
        {
            return new DoseEntity(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                ToUtc(DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)),
                reader.GetInt32(3),
                decimal.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
                reader.GetInt32(6) != 0,
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : Guid.Parse(reader.GetString(8))
            )
            {
                MedicationName = reader.GetString(4),
            };
        }

        /// <summary>
        /// Normalises notes so that empty or whitespace-only text is stored as NULL
        /// rather than an empty string. This keeps display logic to a simple
        /// "show only when present" check and keeps the data clean.
        /// </summary>
        private static string? NormaliseNotes(string? notes) =>
            string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

        /// <summary>
        /// Normalises a date to UTC so doses are stored and returned as UTC regardless of the
        /// server's timezone. A Local value is converted; an Unspecified value is assumed to
        /// already be UTC (relabelled without shifting the clock).
        /// </summary>
        private static DateTime ToUtc(DateTime date) => date.Kind switch
        {
            DateTimeKind.Utc => date,
            DateTimeKind.Local => date.ToUniversalTime(),
            _ => DateTime.SpecifyKind(date, DateTimeKind.Utc)
        };
    }
}
