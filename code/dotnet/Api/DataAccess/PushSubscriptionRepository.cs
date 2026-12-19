using System.Globalization;
using Api.Controllers.Models;
using Microsoft.Data.Sqlite;

namespace Api.DataAccess;

/// <summary>Web Push subscriptions, one row per device (see migration 0013).</summary>
public class PushSubscriptionRepository
{
    private const string SelectSubscriptions =
        "SELECT Endpoint, UserId, P256dh, Auth, CreatedAt FROM PushSubscriptions";

    private readonly string _connectionString;

    public PushSubscriptionRepository(string connectionString)
    {
        _connectionString = ConnectionStrings.WithForeignKeys(connectionString);
    }

    /// <summary>A user's subscriptions, oldest first.</summary>
    public async Task<IReadOnlyList<PushSubscriptionEntity>> GetForUserAsync(string userId)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = $"{SelectSubscriptions} WHERE UserId = $userId ORDER BY CreatedAt";
        command.Parameters.AddWithValue("$userId", userId);
        return await ReadAllAsync(command);
    }

    /// <summary>Every subscription (restore keeps them across its wipe).</summary>
    public async Task<IReadOnlyList<PushSubscriptionEntity>> GetAllAsync()
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = $"{SelectSubscriptions} ORDER BY UserId, CreatedAt";
        return await ReadAllAsync(command);
    }

    /// <summary>
    /// Saves a subscription. A device subscribing again (same endpoint) replaces its row: its
    /// keys, and its user, since the same browser may now be used with a different key. The
    /// original CreatedAt is kept.
    /// </summary>
    public async Task UpsertAsync(PushSubscriptionEntity entity)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO PushSubscriptions (Endpoint, UserId, P256dh, Auth, CreatedAt) " +
            "VALUES ($endpoint, $userId, $p256dh, $auth, $createdAt) " +
            "ON CONFLICT (Endpoint) DO UPDATE SET " +
            "UserId = excluded.UserId, P256dh = excluded.P256dh, Auth = excluded.Auth";
        command.Parameters.AddWithValue("$endpoint", entity.Endpoint);
        command.Parameters.AddWithValue("$userId", entity.UserId);
        command.Parameters.AddWithValue("$p256dh", entity.P256dh);
        command.Parameters.AddWithValue("$auth", entity.Auth);
        command.Parameters.AddWithValue("$createdAt",
            entity.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Deletes the user's subscription for this endpoint; false when they had none.</summary>
    public async Task<bool> DeleteAsync(string userId, string endpoint)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM PushSubscriptions WHERE Endpoint = $endpoint AND UserId = $userId";
        command.Parameters.AddWithValue("$endpoint", endpoint);
        command.Parameters.AddWithValue("$userId", userId);
        return await command.ExecuteNonQueryAsync() > 0;
    }

    /// <summary>Deletes a subscription whatever its user (one the push service says has expired).</summary>
    public async Task DeleteByEndpointAsync(string endpoint)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM PushSubscriptions WHERE Endpoint = $endpoint";
        command.Parameters.AddWithValue("$endpoint", endpoint);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<IReadOnlyList<PushSubscriptionEntity>> ReadAllAsync(SqliteCommand command)
    {
        var results = new List<PushSubscriptionEntity>();
        using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new PushSubscriptionEntity(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                    .ToUniversalTime()));
        }
        return results;
    }
}
