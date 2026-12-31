using System.Net;
using System.Net.Http.Json;
using Api.Controllers.Models;
using AwesomeAssertions;

namespace Tests.Integration;

public class VialHistoryApiTests : IDisposable
{
    private readonly ApiTestFactory _factory = new();
    private static readonly DateOnly Started = new(2025, 3, 14);
    private static readonly DateOnly Finished = new(2025, 4, 11);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetHistory_WithoutApiKey_ReturnsUnauthorized()
    {
        var client = _factory.CreateClientWithKey(null);

        (await client.GetAsync("/api/vials/history")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task EachChangeToAVial_IsRecordedInItsHistory()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m, "From the pharmacy");
        var first = await TakeDoseAsync(client, new DateTime(2025, 3, 15, 8, 0, 0, DateTimeKind.Utc), 1m);
        var second = await TakeDoseAsync(client, new DateTime(2025, 3, 22, 8, 0, 0, DateTimeKind.Utc), 1.5m);
        // Correct the contents and set the remaining amount in one save.
        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(6m, 2m, Started, 2m, "From the pharmacy"));
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        var events = (await GetHistoryAsync(client)).Single().Events;

        events.Select(e => e.EventType).Should().Equal(
            "Started", "DoseDrawn", "DoseDrawn", "Corrected", "RemainingSet", "Finished");
        events[0].Should().Match<VialEventRecord>(e =>
            e.InitialAmountMg == 5m && e.InitialVolumeMl == 2m && e.StartedOn == Started && e.Notes == "From the pharmacy");
        events[1].Should().Match<VialEventRecord>(e =>
            e.DoseId == first && e.AmountMg == 1m && e.OccurredAt == new DateTime(2025, 3, 15, 8, 0, 0, DateTimeKind.Utc));
        events[3].InitialAmountMg.Should().Be(6m);
        events[4].AmountMg.Should().Be(2m);
        events[2].Should().Match<VialEventRecord>(e => e.DoseId == second && e.AmountMg == 1.5m);
        events[5].FinishedOn.Should().Be(Finished);
    }

    [Fact]
    public async Task Description_IsRecordedOnTheStartedAndCorrectedEvents()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m, description: "Blue Pep Pen");

        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m, Description: "Red Pep Pen"));

        var events = (await GetHistoryAsync(client)).Single().Events;
        events.Select(e => e.EventType).Should().Equal("Started", "Corrected");
        events[0].Description.Should().Be("Blue Pep Pen");
        events[1].Description.Should().Be("Red Pep Pen");
        (await GetHistoryAsync(client)).Single().Vial.Description.Should().Be("Red Pep Pen");
    }

    [Fact]
    public async Task DeletingADose_RemovesItFromTheHistory_WhetherTheVialIsActiveOrFinished()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        var first = await TakeDoseAsync(client, new DateTime(2025, 3, 15, 8, 0, 0, DateTimeKind.Utc), 1m);
        var second = await TakeDoseAsync(client, new DateTime(2025, 3, 22, 8, 0, 0, DateTimeKind.Utc), 1.5m);

        await client.DeleteAsync($"/api/dose/{first}");
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));
        await client.DeleteAsync($"/api/dose/{second}");

        (await GetHistoryAsync(client)).Single().Events.Select(e => e.EventType)
            .Should().Equal("Started", "Finished");
    }

    [Fact]
    public async Task ReopeningAVial_RemovesItsFinishedEvent_AndFinishingAgainRecordsOne()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        await client.PostAsync($"/api/vials/{vial.VialId}/reopen", null);

        (await GetHistoryAsync(client)).Single().Events.Select(e => e.EventType).Should().Equal("Started");

        var finishedAgain = Finished.AddDays(7);
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(finishedAgain));

        var events = (await GetHistoryAsync(client)).Single().Events;
        events.Select(e => e.EventType).Should().Equal("Started", "Finished");
        events[1].FinishedOn.Should().Be(finishedAgain);
    }

    [Fact]
    public async Task Update_WithNothingChanged_RecordsNothing()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m));

        (await GetHistoryAsync(client)).Single().Events.Select(e => e.EventType).Should().Equal("Started");
    }

    [Fact]
    public async Task ABackdatedDose_IsPlacedAtItsTakenAtTime()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        // Set the remaining amount now, then record a dose taken before that.
        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 4m));
        await TakeDoseAsync(client, DateTime.UtcNow.AddDays(-2), 1m);

        (await GetHistoryAsync(client)).Single().Events.Select(e => e.EventType)
            .Should().Equal("Started", "DoseDrawn", "RemainingSet");
    }

    [Fact]
    public async Task GetHistory_ReturnsOnlyTheCallersVials_ActiveFirst_ThenFinishedNewestFirst()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        var older = await StartAsync(alice, "Semaglutide", 1m, startedOn: new DateOnly(2025, 1, 1));
        await alice.PostAsJsonAsync($"/api/vials/{older.VialId}/finish", new FinishVialRequest(new DateOnly(2025, 2, 1)));
        var newer = await StartAsync(alice, "Semaglutide", 2m, startedOn: new DateOnly(2025, 2, 1));
        await alice.PostAsJsonAsync($"/api/vials/{newer.VialId}/finish", new FinishVialRequest(new DateOnly(2025, 3, 1)));
        await StartAsync(alice, "Semaglutide", 3m);
        await StartAsync(bob, "Semaglutide", 9m);

        var history = await GetHistoryAsync(alice);

        history.Select(h => h.Vial.InitialAmountMg).Should().Equal(3m, 2m, 1m);
        history.Should().OnlyContain(h => h.Vial.UserId == ApiTestFactory.AliceUserId);
        history.Should().OnlyContain(h => h.Events.All(e => e.VialId == h.Vial.VialId));
    }

    private static async Task<List<VialHistoryRecord>> GetHistoryAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<VialHistoryRecord>>("/api/vials/history"))!;

    private static async Task<VialRecord> StartAsync(
        HttpClient client, string medicationName, decimal amountMg, string? notes = null, DateOnly? startedOn = null,
        string? description = null)
    {
        var response = await client.PostAsJsonAsync("/api/vials",
            new StartVialRequest(medicationName, amountMg, 2m, startedOn ?? Started, notes, description));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<VialRecord>())!;
    }

    /// <summary>Records a dose of Semaglutide and returns its id.</summary>
    private static async Task<Guid> TakeDoseAsync(HttpClient client, DateTime takenAt, decimal amountMg)
    {
        var response = await client.PostAsJsonAsync("/api/dose", new CreateDoseRequest(takenAt, "Semaglutide", amountMg));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return Guid.Parse(response.Headers.Location!.ToString().Split('/').Last());
    }
}
