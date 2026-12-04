using System.Net;
using System.Net.Http.Json;
using Api.Controllers.Models;
using AwesomeAssertions;

namespace Tests.Integration;

public class MedicationsApiTests : IDisposable
{
    private readonly ApiTestFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetMedications_WithoutApiKey_ReturnsUnauthorized()
    {
        var client = _factory.CreateClientWithKey(null);

        var response = await client.GetAsync("/api/medications");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetMedications_ReturnsTheMedicationsInDisplayOrder()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");

        medications!.Select(m => m.Name).Should().Equal("Semaglutide", "Tirzepatide", "Retatrutide");
        medications![0].Should().Be(new Medication(TestMedications.SemaglutideId, "Semaglutide", 7, null, 165, 0.89, 48, "#3b82f6"));
    }

    [Fact]
    public async Task PutDosingInterval_WithoutApiKey_ReturnsUnauthorized()
    {
        var client = _factory.CreateClientWithKey(null);

        var response = await client.PutAsJsonAsync(
            "/api/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(10));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PutDosingInterval_SavesAWholeDayOverride()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync(
            "/api/medications/semaglutide/dosing-interval", new UpdateDosingIntervalRequest(10));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");
        medications!.Single(m => m.Name == "Semaglutide").DosingIntervalDays.Should().Be(10);
    }

    [Fact]
    public async Task PutDosingInterval_WithNull_ReturnsToTheDefault()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsJsonAsync(
            "/api/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(10));

        var response = await client.PutAsJsonAsync(
            "/api/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(null));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");
        var medication = medications!.Single(m => m.Name == "Semaglutide");
        medication.DosingIntervalDays.Should().BeNull();
        medication.DefaultDosingIntervalDays.Should().Be(7);
    }

    [Fact]
    public async Task DosingIntervalOverrides_AreScopedPerUser()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        await alice.PutAsJsonAsync(
            "/api/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(10));

        var aliceMedications = await alice.GetFromJsonAsync<List<Medication>>("/api/medications");
        var bobMedications = await bob.GetFromJsonAsync<List<Medication>>("/api/medications");

        aliceMedications!.Single(m => m.Name == "Semaglutide").DosingIntervalDays.Should().Be(10);
        bobMedications!.Single(m => m.Name == "Semaglutide").DosingIntervalDays.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.5)]
    public async Task PutDosingInterval_WithAValueThatIsNotAPositiveWholeDay_ReturnsBadRequest(double days)
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync(
            "/api/medications/Semaglutide/dosing-interval", new { dosingIntervalDays = days });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PutDosingInterval_ForAnUnknownMedication_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync(
            "/api/medications/Ozempic/dosing-interval", new UpdateDosingIntervalRequest(10));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Ozempic");
    }

    [Fact]
    public async Task PutPause_WithoutApiKey_ReturnsUnauthorized()
    {
        var client = _factory.CreateClientWithKey(null);

        var response = await client.PutAsync("/api/medications/Retatrutide/pause", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PutPause_PausesFromNow_ForThatUserOnly()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);

        var response = await alice.PutAsync("/api/medications/retatrutide/pause", null);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var aliceMedications = await alice.GetFromJsonAsync<List<Medication>>("/api/medications");
        aliceMedications!.Single(m => m.Name == "Retatrutide").PausedAt
            .Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        aliceMedications!.Where(m => m.Name != "Retatrutide").Should().OnlyContain(m => m.PausedAt == null);
        var bobMedications = await bob.GetFromJsonAsync<List<Medication>>("/api/medications");
        bobMedications!.Should().OnlyContain(m => m.PausedAt == null);
    }

    [Fact]
    public async Task DeletePause_Resumes()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsync("/api/medications/Retatrutide/pause", null);

        var response = await client.DeleteAsync("/api/medications/Retatrutide/pause");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");
        medications!.Single(m => m.Name == "Retatrutide").PausedAt.Should().BeNull();
    }

    [Fact]
    public async Task PutDosingInterval_LeavesAPausedMedicationPaused()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsync("/api/medications/Retatrutide/pause", null);

        await client.PutAsJsonAsync(
            "/api/medications/Retatrutide/dosing-interval", new UpdateDosingIntervalRequest(10));

        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");
        var retatrutide = medications!.Single(m => m.Name == "Retatrutide");
        retatrutide.DosingIntervalDays.Should().Be(10);
        retatrutide.PausedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task PauseAndResume_ForAnUnknownMedication_ReturnBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        (await client.PutAsync("/api/medications/Ozempic/pause", null))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.DeleteAsync("/api/medications/Ozempic/pause"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
