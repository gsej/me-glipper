using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Controllers;
using Api.Controllers.Models;
using Api.Push;
using AwesomeAssertions;

namespace Tests.Integration;

/// <summary>Web Push subscriptions and the test notification. Delivery is faked (FakePushDelivery).</summary>
public class PushApiTests : IDisposable
{
    private readonly ApiTestFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private HttpClient Alice => _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
    private HttpClient Bob => _factory.CreateClientWithKey(ApiTestFactory.BobKey);

    private static PushSubscriptionRequest Device(string name) =>
        new($"https://push.example/{name}", $"p256dh-{name}", $"auth-{name}");

    private static async Task Subscribe(HttpClient client, PushSubscriptionRequest device)
    {
        var response = await client.PostAsJsonAsync("/api/push/subscriptions", device);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private static async Task<PushSendResult> SendTest(HttpClient client)
    {
        var response = await client.PostAsync("/api/push/test", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<PushSendResult>())!;
    }

    [Fact]
    public async Task PublicKey_IsTheConfiguredVapidKey()
    {
        var key = await Alice.GetFromJsonAsync<PushPublicKey>("/api/push/public-key");

        key!.PublicKey.Should().Be(ApiTestFactory.VapidPublicKey);
    }

    [Fact]
    public async Task Endpoints_WithoutAKey_AreUnauthorized()
    {
        var anonymous = _factory.CreateClientWithKey(null);

        (await anonymous.GetAsync("/api/push/public-key")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsync("/api/push/test", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Test_SendsToEachOfTheCallersDevicesOnly()
    {
        await Subscribe(Alice, Device("alice-phone"));
        await Subscribe(Alice, Device("alice-laptop"));
        await Subscribe(Bob, Device("bob-phone"));

        var result = await SendTest(Alice);

        result.Should().Be(new PushSendResult(Devices: 2, Delivered: 2, Expired: 0, Failed: 0));
        _factory.PushDelivery.Sent.Select(s => s.Endpoint).Should().BeEquivalentTo(
            "https://push.example/alice-phone", "https://push.example/alice-laptop");
    }

    [Fact]
    public async Task Test_SendsAPayloadTheAngularServiceWorkerShows()
    {
        await Subscribe(Alice, Device("phone"));

        await SendTest(Alice);

        using var payload = JsonDocument.Parse(_factory.PushDelivery.Sent.Single().Payload);
        var notification = payload.RootElement.GetProperty("notification");
        notification.GetProperty("title").GetString().Should().Be("Test from me-glipper");
        notification.GetProperty("data").GetProperty("onActionClick").GetProperty("default")
            .GetProperty("operation").GetString().Should().Be("navigateLastFocusedOrOpen");
    }

    [Fact]
    public async Task Test_WithNoDevices_SendsNothing()
    {
        var result = await SendTest(Alice);

        result.Devices.Should().Be(0);
        _factory.PushDelivery.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Test_RemovesSubscriptionsThePushServiceSaysHaveExpired()
    {
        await Subscribe(Alice, Device("old-phone"));
        await Subscribe(Alice, Device("new-phone"));
        await Subscribe(Alice, Device("offline-phone"));
        _factory.PushDelivery.Results["https://push.example/old-phone"] = PushDeliveryResult.Expired;
        _factory.PushDelivery.Results["https://push.example/offline-phone"] = PushDeliveryResult.Failed;

        var first = await SendTest(Alice);
        var second = await SendTest(Alice);

        first.Should().Be(new PushSendResult(Devices: 3, Delivered: 1, Expired: 1, Failed: 1));
        // A failure isn't an expiry: that subscription stays.
        second.Should().Be(new PushSendResult(Devices: 2, Delivered: 1, Expired: 0, Failed: 1));
    }

    [Fact]
    public async Task Subscribe_Again_DoesNotDuplicateTheDevice()
    {
        await Subscribe(Alice, Device("phone"));
        await Subscribe(Alice, Device("phone"));

        (await SendTest(Alice)).Devices.Should().Be(1);
    }

    [Fact]
    public async Task Subscribe_WithANonHttpsEndpoint_IsRejected()
    {
        var response = await Alice.PostAsJsonAsync("/api/push/subscriptions",
            new PushSubscriptionRequest("http://push.example/phone", "p", "a"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Unsubscribe_RemovesTheDevice()
    {
        await Subscribe(Alice, Device("phone"));

        var response = await Alice.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/push/subscriptions")
        {
            Content = JsonContent.Create(new PushUnsubscribeRequest("https://push.example/phone")),
        });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SendTest(Alice)).Devices.Should().Be(0);
    }

    [Fact]
    public async Task Unsubscribe_CannotRemoveSomeoneElsesDevice()
    {
        await Subscribe(Bob, Device("bob-phone"));

        await Alice.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/push/subscriptions")
        {
            Content = JsonContent.Create(new PushUnsubscribeRequest("https://push.example/bob-phone")),
        });

        (await SendTest(Bob)).Devices.Should().Be(1);
    }

    [Fact]
    public async Task WhileActingAsAManagedUser_TheDeviceIsTheRealCallers()
    {
        await Bob.GetAsync("/api/me");
        (await Alice.PutAsync($"/api/users/{ApiTestFactory.AliceUserId}/manages/{ApiTestFactory.BobUserId}", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var aliceActingAsBob = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        aliceActingAsBob.DefaultRequestHeaders.Add("X-Act-As", ApiTestFactory.BobUserId);

        await Subscribe(aliceActingAsBob, Device("alice-phone"));

        (await SendTest(Alice)).Devices.Should().Be(1);
        (await SendTest(Bob)).Devices.Should().Be(0);
        (await SendTest(aliceActingAsBob)).Devices.Should().Be(1);
    }

    [Fact]
    public async Task Restore_KeepsTheSubscriptionsOfRestoredUsersOnly()
    {
        await Bob.GetAsync("/api/me");
        await Subscribe(Alice, Device("alice-phone"));
        await Subscribe(Bob, Device("bob-phone"));

        var response = await Alice.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId, true) },
            Array.Empty<DoseRecord>()));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        (await SendTest(Alice)).Devices.Should().Be(1);
        // Bob isn't in the backup, so he and his subscription are gone; his key recreates only
        // his user row.
        (await SendTest(Bob)).Devices.Should().Be(0);
    }

    [Fact]
    public async Task ReminderTime_DefaultsToTheConfiguredTime()
    {
        var details = await Alice.GetFromJsonAsync<ReminderTimeDetails>("/api/push/reminder-time");

        details.Should().Be(new ReminderTimeDetails(null, "08:00", "Europe/London"));
    }

    [Fact]
    public async Task ReminderTime_CanBeSetAndCleared()
    {
        var set = await Alice.PutAsJsonAsync("/api/push/reminder-time", new UpdateReminderTimeRequest("07:30"));
        set.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Alice.GetFromJsonAsync<ReminderTimeDetails>("/api/push/reminder-time"))!
            .ReminderTime.Should().Be("07:30");

        await Alice.PutAsJsonAsync("/api/push/reminder-time", new UpdateReminderTimeRequest(null));
        (await Alice.GetFromJsonAsync<ReminderTimeDetails>("/api/push/reminder-time"))!
            .ReminderTime.Should().BeNull();
    }

    [Theory]
    [InlineData("8:00")]
    [InlineData("25:00")]
    [InlineData("morning")]
    public async Task ReminderTime_ThatIsntHHmm_IsRejected(string value)
    {
        var response = await Alice.PutAsJsonAsync("/api/push/reminder-time", new UpdateReminderTimeRequest(value));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ReminderTime_WhileActingAsAManagedUser_IsTheRealCallers()
    {
        await Bob.GetAsync("/api/me");
        await Alice.PutAsync($"/api/users/{ApiTestFactory.AliceUserId}/manages/{ApiTestFactory.BobUserId}", null);
        var aliceActingAsBob = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        aliceActingAsBob.DefaultRequestHeaders.Add("X-Act-As", ApiTestFactory.BobUserId);

        await aliceActingAsBob.PutAsJsonAsync("/api/push/reminder-time", new UpdateReminderTimeRequest("06:45"));

        (await Alice.GetFromJsonAsync<ReminderTimeDetails>("/api/push/reminder-time"))!.ReminderTime.Should().Be("06:45");
        (await Bob.GetFromJsonAsync<ReminderTimeDetails>("/api/push/reminder-time"))!.ReminderTime.Should().BeNull();
    }

    [Fact]
    public async Task Backup_RoundTripsReminderTimes()
    {
        await Alice.PutAsJsonAsync("/api/push/reminder-time", new UpdateReminderTimeRequest("07:30"));
        var backup = await Alice.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Users!.Single(u => u.UserId == ApiTestFactory.AliceUserId).ReminderTime.Should().Be("07:30");

        await Alice.PutAsJsonAsync("/api/push/reminder-time", new UpdateReminderTimeRequest(null));
        (await Alice.PostAsJsonAsync("/api/backup/restore", backup)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Alice.GetFromJsonAsync<ReminderTimeDetails>("/api/push/reminder-time"))!.ReminderTime.Should().Be("07:30");
    }

    [Fact]
    public async Task Backup_DoesNotContainSubscriptions()
    {
        await Subscribe(Alice, Device("alice-phone"));

        var json = await Alice.GetStringAsync("/api/backup");

        json.Should().NotContain("push.example");
    }
}
