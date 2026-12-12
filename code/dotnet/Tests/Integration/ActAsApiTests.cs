using System.Net;
using System.Net.Http.Json;
using Api.Controllers;
using Api.Controllers.Models;
using AwesomeAssertions;

namespace Tests.Integration;

/// <summary>
/// Acting as a managed user via the X-Act-As header. alice is the admin (Admin:InitialUser);
/// each test sets up who manages whom.
/// </summary>
public class ActAsApiTests : IDisposable
{
    private readonly ApiTestFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin => _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

    private HttpClient ClientActingAs(string apiKey, string actAs)
    {
        var client = _factory.CreateClientWithKey(apiKey);
        client.DefaultRequestHeaders.Add("X-Act-As", actAs);
        return client;
    }

    /// <summary>Creates bob's row (by authenticating) and makes <paramref name="manager"/> manage <paramref name="managed"/>.</summary>
    private async Task Manage(string manager, string managed)
    {
        await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetAsync("/api/me");
        var response = await Admin.PutAsync($"/api/users/{manager}/manages/{managed}", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Me_WhenActingAsAManagedUser_IsThatUserWithTheRealCaller()
    {
        await Manage(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId);

        var me = await ClientActingAs(ApiTestFactory.AliceKey, ApiTestFactory.BobUserId)
            .GetFromJsonAsync<MeDetails>("/api/me");

        me!.UserId.Should().Be(ApiTestFactory.BobUserId);
        me.IsAdmin.Should().BeFalse();
        me.RealUserId.Should().Be(ApiTestFactory.AliceUserId);
        me.CanActAs.Should().Equal(ApiTestFactory.BobUserId);
    }

    [Fact]
    public async Task Me_WithoutActingAs_HasNoRealUserAndListsWhoYouCanActAs()
    {
        await Manage(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId);

        var alice = await Admin.GetFromJsonAsync<MeDetails>("/api/me");
        var bob = await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetFromJsonAsync<MeDetails>("/api/me");

        alice!.RealUserId.Should().BeNull();
        alice.CanActAs.Should().Equal(ApiTestFactory.BobUserId);
        bob!.CanActAs.Should().BeEmpty();
    }

    [Fact]
    public async Task ActingAsYourself_IsTheSameAsNoHeader()
    {
        var me = await ClientActingAs(ApiTestFactory.AliceKey, ApiTestFactory.AliceUserId)
            .GetFromJsonAsync<MeDetails>("/api/me");

        me!.UserId.Should().Be(ApiTestFactory.AliceUserId);
        me.RealUserId.Should().BeNull();
        me.IsAdmin.Should().BeTrue();
    }

    [Fact]
    public async Task ActingAsSomeoneYouDontManage_IsForbidden()
    {
        // Bob is managed by nobody; alice is admin but that doesn't let her act as him.
        await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetAsync("/api/me");

        var response = await ClientActingAs(ApiTestFactory.AliceKey, ApiTestFactory.BobUserId).GetAsync("/api/me");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ActingAs_TheManagedUserCantActAsTheirManager()
    {
        await Manage(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId);

        var response = await ClientActingAs(ApiTestFactory.BobKey, ApiTestFactory.AliceUserId).GetAsync("/api/doses");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ActingAs_AfterTheRelationshipIsRemoved_IsForbidden()
    {
        await Manage(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId);
        await Admin.DeleteAsync($"/api/users/{ApiTestFactory.AliceUserId}/manages/{ApiTestFactory.BobUserId}");

        var response = await ClientActingAs(ApiTestFactory.AliceKey, ApiTestFactory.BobUserId).GetAsync("/api/me");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Doses_WhenActingAs_ReadAndWriteTheManagedUsersData()
    {
        await Manage(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId);
        var takenAt = new DateTime(2025, 1, 15, 0, 0, 0, DateTimeKind.Utc);
        await Admin.PostAsJsonAsync("/api/dose", new CreateDoseRequest(takenAt, "Semaglutide", 1.0m));

        var actingAsBob = ClientActingAs(ApiTestFactory.AliceKey, ApiTestFactory.BobUserId);
        var post = await actingAsBob.PostAsJsonAsync("/api/dose", new CreateDoseRequest(takenAt, "Tirzepatide", 2.5m));

        post.EnsureSuccessStatusCode();
        var bobsOwn = await _factory.CreateClientWithKey(ApiTestFactory.BobKey)
            .GetFromJsonAsync<DosesCollection>("/api/doses");
        bobsOwn!.DoseRecords!.Should().ContainSingle()
            .Which.Should().Match<DoseRecord>(r => r.MedicationName == "Tirzepatide" && r.UserId == ApiTestFactory.BobUserId);
        var seenAsBob = await actingAsBob.GetFromJsonAsync<DosesCollection>("/api/doses");
        seenAsBob!.DoseRecords!.Should().ContainSingle().Which.MedicationName.Should().Be("Tirzepatide");
    }

    [Fact]
    public async Task AdminEndpoints_WhenActingAs_AreForbiddenEvenForAnAdmin()
    {
        // Bob is an admin too, so acting as him must not be what decides this.
        await Manage(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId);
        await Admin.PutAsJsonAsync($"/api/users/{ApiTestFactory.BobUserId}", new UpdateUserRequest(true));
        var actingAsBob = ClientActingAs(ApiTestFactory.AliceKey, ApiTestFactory.BobUserId);

        var users = await actingAsBob.GetAsync("/api/users");
        var update = await actingAsBob.PutAsJsonAsync($"/api/users/{ApiTestFactory.BobUserId}", new UpdateUserRequest(true));
        var manages = await actingAsBob.PutAsync($"/api/users/{ApiTestFactory.BobUserId}/manages/{ApiTestFactory.AliceUserId}", null);
        var medications = await actingAsBob.GetAsync($"/api/users/{ApiTestFactory.BobUserId}/medications");
        var backup = await actingAsBob.GetAsync("/api/backup");
        var restore = await actingAsBob.PostAsJsonAsync("/api/backup/restore",
            new Backup(Array.Empty<User>(), Array.Empty<DoseRecord>()));

        users.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        update.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        manages.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        medications.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        backup.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        restore.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
