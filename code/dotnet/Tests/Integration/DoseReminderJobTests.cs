using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Controllers;
using Api.Controllers.Models;
using Api.Push;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Tests.Integration;

/// <summary>
/// The daily reminder job against the real database, run by hand at fixed times (the
/// background service is off in tests). Delivery is faked. January, so London is on UTC.
/// </summary>
public class DoseReminderJobTests : IDisposable
{
    private readonly ApiTestFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private HttpClient Alice => _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
    private HttpClient Bob => _factory.CreateClientWithKey(ApiTestFactory.BobKey);

    // 14 January 2026; Semaglutide's default interval is 7 days.
    private static readonly DateTime Morning = new(2026, 1, 14, 8, 30, 0, DateTimeKind.Utc);

    private async Task RunJob(DateTime nowUtc)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DoseReminderJob>().RunOnceAsync(nowUtc);
    }

    private static async Task Dose(HttpClient client, DateTime takenAt, string medication = "Semaglutide")
    {
        var response = await client.PostAsJsonAsync("/api/dose", new CreateDoseRequest(takenAt, medication, 1.0m));
        response.IsSuccessStatusCode.Should().BeTrue();
    }

    private static async Task Subscribe(HttpClient client, string device)
    {
        var response = await client.PostAsJsonAsync("/api/push/subscriptions",
            new PushSubscriptionRequest($"https://push.example/{device}", "p256dh", "auth"));
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private List<string> SentBodies() =>
        _factory.PushDelivery.Sent
            .Select(s => JsonDocument.Parse(s.Payload).RootElement
                .GetProperty("notification").GetProperty("body").GetString()!)
            .ToList();

    [Fact]
    public async Task SendsTheReminder_OnceTheDefaultTimeHasPassed()
    {
        await Dose(Alice, Morning.AddDays(-7));
        await Subscribe(Alice, "phone");

        await RunJob(Morning.Date.AddHours(7).AddMinutes(55));
        _factory.PushDelivery.Sent.Should().BeEmpty();

        await RunJob(Morning);
        SentBodies().Should().Equal("Semaglutide: due today");
    }

    [Fact]
    public async Task SendsOnlyOncePerDay()
    {
        await Dose(Alice, Morning.AddDays(-7));
        await Subscribe(Alice, "phone");

        await RunJob(Morning);
        await RunJob(Morning.AddMinutes(5));
        await RunJob(Morning.AddHours(10));

        _factory.PushDelivery.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task SendsLate_WhenTheJobDidntRunAtTheTime()
    {
        await Dose(Alice, Morning.AddDays(-7));
        await Subscribe(Alice, "phone");

        await RunJob(Morning.Date.AddHours(21));

        _factory.PushDelivery.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task RemindsAgainTheNextDay_WhenTheDoseStillHasntBeenLogged()
    {
        await Dose(Alice, Morning.AddDays(-7));
        await Subscribe(Alice, "phone");

        await RunJob(Morning);
        await RunJob(Morning.AddDays(1));
        await RunJob(Morning.AddDays(2));

        SentBodies().Should().Equal("Semaglutide: due today", "Semaglutide: due yesterday");
    }

    [Fact]
    public async Task DoesNotRemindTheNextDay_OnceTheDoseIsLogged()
    {
        await Dose(Alice, Morning.AddDays(-7));
        await Subscribe(Alice, "phone");

        await RunJob(Morning);
        await Dose(Alice, Morning.AddHours(2));
        await RunJob(Morning.AddDays(1));

        _factory.PushDelivery.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task UsesEachUsersOwnReminderTime()
    {
        await Bob.GetAsync("/api/me");
        await Dose(Alice, Morning.AddDays(-7));
        await Dose(Bob, Morning.AddDays(-7));
        await Subscribe(Alice, "alice-phone");
        await Subscribe(Bob, "bob-phone");
        (await Bob.PutAsJsonAsync("/api/push/reminder-time", new UpdateReminderTimeRequest("18:15")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        await RunJob(Morning);
        _factory.PushDelivery.Sent.Select(s => s.Endpoint).Should().Equal("https://push.example/alice-phone");

        await RunJob(Morning.Date.AddHours(18).AddMinutes(15));
        _factory.PushDelivery.Sent.Select(s => s.Endpoint)
            .Should().Equal("https://push.example/alice-phone", "https://push.example/bob-phone");
    }

    [Fact]
    public async Task UsersWithoutDevices_AreSkipped()
    {
        await Dose(Alice, Morning.AddDays(-7));

        await RunJob(Morning);
        await Subscribe(Alice, "phone");
        await RunJob(Morning.AddMinutes(5));

        // Turning reminders on later the same day still gets that day's reminder.
        _factory.PushDelivery.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task WithNothingDue_SendsNothing_AndTheDayIsDone()
    {
        await Dose(Alice, Morning.AddDays(-3));
        await Subscribe(Alice, "phone");

        await RunJob(Morning);
        // A dose logged later that makes something due today doesn't produce a second run today.
        await Dose(Alice, Morning.AddDays(-7), "Tirzepatide");
        await RunJob(Morning.AddHours(1));

        _factory.PushDelivery.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task IncludesTheDosesOfManagedUsers()
    {
        await Bob.GetAsync("/api/me");
        (await Alice.PutAsync($"/api/users/{ApiTestFactory.AliceUserId}/manages/{ApiTestFactory.BobUserId}", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await Dose(Alice, Morning.AddDays(-7));
        await Dose(Bob, Morning.AddDays(-5), "Tirzepatide");
        await Subscribe(Alice, "alice-phone");

        await RunJob(Morning);

        SentBodies().Should().Equal("Semaglutide: due today\nbob, Tirzepatide: due today");
    }

    [Fact]
    public async Task WhenEveryDeviceFails_TriesAgainOnTheNextRun()
    {
        await Dose(Alice, Morning.AddDays(-7));
        await Subscribe(Alice, "phone");
        _factory.PushDelivery.Results["https://push.example/phone"] = PushDeliveryResult.Failed;

        await RunJob(Morning);
        _factory.PushDelivery.Results.Clear();
        await RunJob(Morning.AddMinutes(5));
        await RunJob(Morning.AddMinutes(10));

        _factory.PushDelivery.Sent.Should().HaveCount(2);
    }
}
