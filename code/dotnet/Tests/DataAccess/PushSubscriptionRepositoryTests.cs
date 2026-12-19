using Api.Controllers.Models;
using Api.DataAccess;
using AwesomeAssertions;

namespace Tests.DataAccess;

public class PushSubscriptionRepositoryTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"push-subscription-repo-tests-{Guid.NewGuid():N}.db");
    private readonly PushSubscriptionRepository _repository;
    private readonly UserRepository _users;

    public PushSubscriptionRepositoryTests()
    {
        DatabaseMigrator.Migrate($"Data Source={_dbPath}");
        _repository = new PushSubscriptionRepository($"Data Source={_dbPath}");
        _users = new UserRepository($"Data Source={_dbPath}");
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private static PushSubscriptionEntity Subscription(string endpoint, string userId, string key = "key") =>
        new(endpoint, userId, $"p256dh-{key}", $"auth-{key}", new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task UpsertThenGetForUser_RoundTrips()
    {
        await _users.EnsureExistsAsync("alice");
        await _repository.UpsertAsync(Subscription("https://push.example/a", "alice"));

        var subscriptions = await _repository.GetForUserAsync("alice");

        subscriptions.Should().ContainSingle()
            .Which.Should().Be(Subscription("https://push.example/a", "alice"));
    }

    [Fact]
    public async Task GetForUser_OnlyReturnsThatUsersSubscriptions()
    {
        await _users.EnsureExistsAsync("alice");
        await _users.EnsureExistsAsync("bob");
        await _repository.UpsertAsync(Subscription("https://push.example/a", "alice"));
        await _repository.UpsertAsync(Subscription("https://push.example/b", "bob"));

        (await _repository.GetForUserAsync("alice")).Select(s => s.Endpoint)
            .Should().Equal("https://push.example/a");
    }

    [Fact]
    public async Task Upsert_ForAnExistingEndpoint_ReplacesKeysAndUserButKeepsCreatedAt()
    {
        await _users.EnsureExistsAsync("alice");
        await _users.EnsureExistsAsync("bob");
        await _repository.UpsertAsync(Subscription("https://push.example/a", "alice", "old"));

        await _repository.UpsertAsync(Subscription("https://push.example/a", "bob", "new") with
        {
            CreatedAt = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc),
        });

        (await _repository.GetForUserAsync("alice")).Should().BeEmpty();
        var bob = (await _repository.GetForUserAsync("bob")).Should().ContainSingle().Subject;
        bob.P256dh.Should().Be("p256dh-new");
        bob.Auth.Should().Be("auth-new");
        bob.CreatedAt.Should().Be(new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task Delete_OnlyDeletesTheUsersOwnSubscription()
    {
        await _users.EnsureExistsAsync("alice");
        await _repository.UpsertAsync(Subscription("https://push.example/a", "alice"));

        (await _repository.DeleteAsync("bob", "https://push.example/a")).Should().BeFalse();
        (await _repository.DeleteAsync("alice", "https://push.example/a")).Should().BeTrue();
        (await _repository.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DeletingAUser_DeletesTheirSubscriptions()
    {
        await _users.EnsureExistsAsync("alice");
        await _repository.UpsertAsync(Subscription("https://push.example/a", "alice"));

        await _users.HardDeleteAsync(new UserEntity("alice"));

        (await _repository.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Upsert_ForAnUnknownUser_IsRejected()
    {
        var act = () => _repository.UpsertAsync(Subscription("https://push.example/a", "nobody"));

        await act.Should().ThrowAsync<Microsoft.Data.Sqlite.SqliteException>();
    }
}
