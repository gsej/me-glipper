using System.Globalization;
using Api.Controllers.Models;
using Microsoft.Data.Sqlite;

namespace Api.DataAccess
{
    public class UserRepository
    {
        private readonly string _connectionString;

        public UserRepository(string connectionString)
        {
            _connectionString = ConnectionStrings.WithForeignKeys(connectionString);
        }

        /// <summary>
        /// Gets all user entries.
        /// </summary>
        public async Task<IEnumerable<UserEntity>> GetAllAsync()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT UserId, IsAdmin, ReminderTime, OidcSubject FROM Users ORDER BY UserId";

            var results = new List<UserEntity>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(ReadUserEntity(reader));
            }
            return results;
        }

        public async Task<UserEntity?> GetByIdAsync(string userId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT UserId, IsAdmin, ReminderTime, OidcSubject FROM Users WHERE UserId = $userId";
            command.Parameters.AddWithValue("$userId", userId);

            using var reader = await command.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return ReadUserEntity(reader);
            }
            return null;
        }

        /// <summary>The user linked to this Keycloak user, or null.</summary>
        public async Task<UserEntity?> GetByOidcSubjectAsync(string subject)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT UserId, IsAdmin, ReminderTime, OidcSubject FROM Users WHERE OidcSubject = $subject";
            command.Parameters.AddWithValue("$subject", subject);

            using var reader = await command.ExecuteReaderAsync();
            return await reader.ReadAsync() ? ReadUserEntity(reader) : null;
        }

        /// <summary>
        /// Finds the user for someone who has just signed in through Keycloak, and returns their
        /// UserId. A Keycloak user already linked keeps their user, whatever their username is now.
        /// Otherwise links them to the user named <paramref name="username"/>, creating it if there
        /// is none. Returns null if that user is linked to a different Keycloak user.
        /// </summary>
        public async Task<string?> LinkOidcSubjectAsync(string subject, string username)
        {
            if (await GetByOidcSubjectAsync(subject) is { } linked)
                return linked.UserId;

            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            // One statement, so two first sign-ins at once can't both link the same user.
            command.CommandText = """
                INSERT INTO Users (UserId, OidcSubject) VALUES ($userId, $subject)
                ON CONFLICT (UserId) DO UPDATE SET OidcSubject = excluded.OidcSubject
                WHERE OidcSubject IS NULL OR OidcSubject = excluded.OidcSubject
                """;
            command.Parameters.AddWithValue("$userId", username);
            command.Parameters.AddWithValue("$subject", subject);
            return await command.ExecuteNonQueryAsync() == 1 ? username : null;
        }

        /// <summary>
        /// Inserts a user row if one does not already exist. Idempotent and safe under
        /// concurrent callers (relies on the UserId primary key), so it can be called on
        /// every authenticated request to guarantee the auth identity has a profile row.
        /// </summary>
        public async Task EnsureExistsAsync(string userId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "INSERT OR IGNORE INTO Users (UserId) VALUES ($userId)";
            command.Parameters.AddWithValue("$userId", userId);
            await command.ExecuteNonQueryAsync();
        }

        public async Task AddAsync(UserEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText =
                "INSERT INTO Users (UserId, IsAdmin, ReminderTime, OidcSubject) VALUES ($userId, $isAdmin, $reminderTime, $oidcSubject)";
            command.Parameters.AddWithValue("$userId", entity.UserId);
            command.Parameters.AddWithValue("$isAdmin", entity.IsAdmin ? 1 : 0);
            command.Parameters.AddWithValue("$reminderTime", (object?)entity.ReminderTime ?? DBNull.Value);
            command.Parameters.AddWithValue("$oidcSubject", (object?)entity.OidcSubject ?? DBNull.Value);
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Changes a user's admin flag. Returns false if there is no such user.</summary>
        public async Task<bool> UpdateAsync(UserEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "UPDATE Users SET IsAdmin = $isAdmin WHERE UserId = $userId";
            command.Parameters.AddWithValue("$userId", entity.UserId);
            command.Parameters.AddWithValue("$isAdmin", entity.IsAdmin ? 1 : 0);
            return await command.ExecuteNonQueryAsync() == 1;
        }

        public async Task<bool> AnyAdminAsync()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT EXISTS (SELECT 1 FROM Users WHERE IsAdmin = 1)";
            return (long)(await command.ExecuteScalarAsync())! != 0;
        }

        /// <summary>
        /// Bootstraps the first admin: if no user is an admin, makes <paramref name="userId"/>
        /// one, creating their row if needed. Does nothing once any admin exists. Returns true
        /// if it made <paramref name="userId"/> admin.
        /// </summary>
        public async Task<bool> EnsureInitialAdminAsync(string userId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction();

            var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO Users (UserId)
                SELECT $userId
                WHERE NOT EXISTS (SELECT 1 FROM Users WHERE IsAdmin = 1)
                """;
            insert.Parameters.AddWithValue("$userId", userId);
            await insert.ExecuteNonQueryAsync();

            var promote = connection.CreateCommand();
            promote.Transaction = transaction;
            promote.CommandText = """
                UPDATE Users SET IsAdmin = 1
                WHERE UserId = $userId AND NOT EXISTS (SELECT 1 FROM Users WHERE IsAdmin = 1)
                """;
            promote.Parameters.AddWithValue("$userId", userId);
            var promoted = await promote.ExecuteNonQueryAsync() == 1;

            await transaction.CommitAsync();
            return promoted;
        }

        private static UserEntity ReadUserEntity(SqliteDataReader reader) =>
            new(reader.GetString(0), reader.GetInt64(1) != 0, reader.IsDBNull(3) ? null : reader.GetString(3))
            {
                ReminderTime = reader.IsDBNull(2) ? null : reader.GetString(2),
            };

        /// <summary>Sets the user's reminder time ("HH:mm"), or null for the default. False if there is no such user.</summary>
        public async Task<bool> SetReminderTimeAsync(string userId, string? reminderTime)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "UPDATE Users SET ReminderTime = $reminderTime WHERE UserId = $userId";
            command.Parameters.AddWithValue("$userId", userId);
            command.Parameters.AddWithValue("$reminderTime", (object?)reminderTime ?? DBNull.Value);
            return await command.ExecuteNonQueryAsync() == 1;
        }

        /// <summary>
        /// The users who could get a reminder: those with at least one push subscription, with
        /// their reminder time and the local date their last reminder was dealt with.
        /// </summary>
        public async Task<IReadOnlyList<ReminderCandidate>> GetReminderCandidatesAsync()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = """
                SELECT u.UserId, u.ReminderTime, u.ReminderLastSentOn FROM Users u
                WHERE EXISTS (SELECT 1 FROM PushSubscriptions p WHERE p.UserId = u.UserId)
                ORDER BY u.UserId
                """;

            var results = new List<ReminderCandidate>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(new ReminderCandidate(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2)
                        ? null
                        : DateOnly.ParseExact(reader.GetString(2), LocalDateFormat, CultureInfo.InvariantCulture)));
            }
            return results;
        }

        /// <summary>Records that the user's reminder for <paramref name="localDate"/> has been dealt with.</summary>
        public async Task MarkReminderSentAsync(string userId, DateOnly localDate)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "UPDATE Users SET ReminderLastSentOn = $date WHERE UserId = $userId";
            command.Parameters.AddWithValue("$userId", userId);
            command.Parameters.AddWithValue("$date", localDate.ToString(LocalDateFormat, CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync();
        }

        private const string LocalDateFormat = "yyyy-MM-dd";

        /// <summary>Every "manages" relationship, ordered by manager then managed user.</summary>
        public async Task<IReadOnlyList<ManagesRecord>> GetManagesAsync()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT ManagerUserId, ManagedUserId FROM Manages ORDER BY ManagerUserId, ManagedUserId";

            var results = new List<ManagesRecord>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(new ManagesRecord(reader.GetString(0), reader.GetString(1)));
            }
            return results;
        }

        /// <summary>Whether <paramref name="managerUserId"/> manages <paramref name="managedUserId"/>.</summary>
        public async Task<bool> ManagesAsync(string managerUserId, string managedUserId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = """
                SELECT EXISTS (SELECT 1 FROM Manages WHERE ManagerUserId = $manager AND ManagedUserId = $managed)
                """;
            command.Parameters.AddWithValue("$manager", managerUserId);
            command.Parameters.AddWithValue("$managed", managedUserId);
            return (long)(await command.ExecuteScalarAsync())! != 0;
        }

        /// <summary>Records that one user manages another. Idempotent. Both users must exist.</summary>
        public async Task AddManagesAsync(string managerUserId, string managedUserId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = """
                INSERT OR IGNORE INTO Manages (ManagerUserId, ManagedUserId) VALUES ($manager, $managed)
                """;
            command.Parameters.AddWithValue("$manager", managerUserId);
            command.Parameters.AddWithValue("$managed", managedUserId);
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Removes a "manages" relationship. Does nothing if there isn't one.</summary>
        public async Task RemoveManagesAsync(string managerUserId, string managedUserId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Manages WHERE ManagerUserId = $manager AND ManagedUserId = $managed";
            command.Parameters.AddWithValue("$manager", managerUserId);
            command.Parameters.AddWithValue("$managed", managedUserId);
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Removes every "manages" relationship (used by restore).</summary>
        public async Task DeleteAllManagesAsync()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Manages";
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Deletes a user; their "manages" relationships go with them (ON DELETE CASCADE).</summary>
        public async Task HardDeleteAsync(UserEntity entity)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Users WHERE UserId = $userId";
            command.Parameters.AddWithValue("$userId", entity.UserId);
            await command.ExecuteNonQueryAsync();
        }
    }
}
