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
}
