using System.Net;
using System.Net.Http.Json;
using Api.Controllers;
using Api.Controllers.Models;
using AwesomeAssertions;

namespace Tests.Integration;

public class UserApiTests : IDisposable
{
    // Admin:InitialUser is alice (the factory's default), so alice is the admin.
    private readonly ApiTestFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Me_ForTheInitialAdmin_ReturnsAdmin()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var me = await client.GetFromJsonAsync<UserDetails>("/api/me");

        me!.UserId.Should().Be(ApiTestFactory.AliceUserId);
        me.IsAdmin.Should().BeTrue();
    }

    [Fact]
    public async Task Me_ForAnotherUser_ReturnsNotAdmin()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.BobKey);

        var me = await client.GetFromJsonAsync<UserDetails>("/api/me");

        me!.UserId.Should().Be(ApiTestFactory.BobUserId);
        me.IsAdmin.Should().BeFalse();
    }

    [Fact]
    public async Task Me_WithoutAnApiKey_IsUnauthorized()
    {
        var client = _factory.CreateClientWithKey(null);

        var response = await client.GetAsync("/api/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Me_WithABlankApiKey_IsUnauthorized_EvenWhenAUserHasABlankKey(string key)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-API-Key", key);

        var response = await client.GetAsync("/api/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_WithNoInitialAdminSetting_NobodyIsAdmin()
    {
        using var factory = new ApiTestFactory(initialAdmin: null);
        var client = factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var me = await client.GetFromJsonAsync<UserDetails>("/api/me");

        me!.IsAdmin.Should().BeFalse();
    }

    [Fact]
    public async Task Users_ForANonAdmin_IsForbidden()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.BobKey);

        var get = await client.GetAsync("/api/users");
        var put = await client.PutAsJsonAsync($"/api/users/{ApiTestFactory.BobUserId}",
            new UpdateUserRequest(true));

        get.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        put.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var me = await client.GetFromJsonAsync<UserDetails>("/api/me");
        me!.IsAdmin.Should().BeFalse();
    }

    [Fact]
    public async Task Users_ForAnAdmin_ListsEveryUser()
    {
        await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetAsync("/api/me");
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var users = await client.GetFromJsonAsync<List<UserDetails>>("/api/users");

        users!.Select(u => u.UserId).Should().Equal(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId);
    }

    [Fact]
    public async Task Update_ByAnAdmin_ChangesTheUser()
    {
        await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetAsync("/api/me");
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync($"/api/users/{ApiTestFactory.BobUserId}",
            new UpdateUserRequest(true));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var bob = await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetFromJsonAsync<UserDetails>("/api/me");
        bob!.IsAdmin.Should().BeTrue();
    }

    [Fact]
    public async Task Update_ForAnUnknownUser_IsNotFound()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync("/api/users/nobody", new UpdateUserRequest(false));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Update_RemovingYourOwnAdmin_IsRefused()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync($"/api/users/{ApiTestFactory.AliceUserId}",
            new UpdateUserRequest(false));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var me = await client.GetFromJsonAsync<UserDetails>("/api/me");
        me!.IsAdmin.Should().BeTrue();
    }

    private static string IntervalUrl(string userId, string medicationName) =>
        $"/api/users/{userId}/medications/{medicationName}/dosing-interval";

    [Fact]
    public async Task UserMedications_ForANonAdmin_AreForbidden()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.BobKey);

        var get = await client.GetAsync($"/api/users/{ApiTestFactory.BobUserId}/medications");
        var put = await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.BobUserId, "Semaglutide"), new UpdateDosingIntervalRequest(10));

        get.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        put.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");
        medications!.Single(m => m.Name == "Semaglutide").DosingIntervalDays.Should().BeNull();
    }

    [Fact]
    public async Task UserMedications_WithoutApiKey_AreUnauthorized()
    {
        var client = _factory.CreateClientWithKey(null);

        var response = await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.AliceUserId, "Semaglutide"), new UpdateDosingIntervalRequest(10));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UserMedications_ForAnUnknownUser_AreNotFound()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var get = await client.GetAsync("/api/users/nobody/medications");
        var put = await client.PutAsJsonAsync(
            IntervalUrl("nobody", "Semaglutide"), new UpdateDosingIntervalRequest(10));

        get.StatusCode.Should().Be(HttpStatusCode.NotFound);
        put.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UserMedications_ListsEveryMedicationWithTheUsersInterval()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.AliceUserId, "Tirzepatide"), new UpdateDosingIntervalRequest(10));

        var settings = await client.GetFromJsonAsync<List<UserMedicationSetting>>(
            $"/api/users/{ApiTestFactory.AliceUserId}/medications");

        settings!.Select(s => s.MedicationName).Should().Equal("Semaglutide", "Tirzepatide", "Retatrutide");
        settings![0].Should().Be(new UserMedicationSetting("Semaglutide", 7, null));
        settings![1].DosingIntervalDays.Should().Be(10);
    }

    [Fact]
    public async Task PutDosingInterval_ByAnAdmin_SetsAnotherUsersOverride()
    {
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        await bob.GetAsync("/api/me");
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await alice.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.BobUserId, "semaglutide"), new UpdateDosingIntervalRequest(10));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var bobMedications = await bob.GetFromJsonAsync<List<Medication>>("/api/medications");
        bobMedications!.Single(m => m.Name == "Semaglutide").DosingIntervalDays.Should().Be(10);
        var aliceMedications = await alice.GetFromJsonAsync<List<Medication>>("/api/medications");
        aliceMedications!.Single(m => m.Name == "Semaglutide").DosingIntervalDays.Should().BeNull();
    }

    [Fact]
    public async Task PutDosingInterval_WithNull_ReturnsToTheDefault()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.AliceUserId, "Semaglutide"), new UpdateDosingIntervalRequest(10));

        var response = await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.AliceUserId, "Semaglutide"), new UpdateDosingIntervalRequest(null));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");
        var medication = medications!.Single(m => m.Name == "Semaglutide");
        medication.DosingIntervalDays.Should().BeNull();
        medication.DefaultDosingIntervalDays.Should().Be(7);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.5)]
    public async Task PutDosingInterval_WithAValueThatIsNotAPositiveWholeDay_ReturnsBadRequest(double days)
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.AliceUserId, "Semaglutide"), new { dosingIntervalDays = days });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PutDosingInterval_ForAnUnknownMedication_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.AliceUserId, "Ozempic"), new UpdateDosingIntervalRequest(10));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Ozempic");
    }

    [Fact]
    public async Task PutDosingInterval_LeavesAPausedMedicationPaused()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsync("/api/medications/Retatrutide/pause", null);

        await client.PutAsJsonAsync(
            IntervalUrl(ApiTestFactory.AliceUserId, "Retatrutide"), new UpdateDosingIntervalRequest(10));

        var medications = await client.GetFromJsonAsync<List<Medication>>("/api/medications");
        var retatrutide = medications!.Single(m => m.Name == "Retatrutide");
        retatrutide.DosingIntervalDays.Should().Be(10);
        retatrutide.PausedAt.Should().NotBeNull();
    }

    private async Task<HttpClient> AdminWithBobSeeded()
    {
        // Bob's row exists only once he has authenticated.
        await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetAsync("/api/me");
        return _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
    }

    private static string ManagesUrl(string managerId, string managedId) =>
        $"/api/users/{managerId}/manages/{managedId}";

    [Fact]
    public async Task AddManages_ByAnAdmin_ShowsOnBothUsers()
    {
        var admin = await AdminWithBobSeeded();

        var response = await admin.PutAsync(ManagesUrl(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId), null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var alice = await admin.GetFromJsonAsync<UserDetails>("/api/me");
        alice!.Manages.Should().Equal(ApiTestFactory.BobUserId);
        alice.ManagedBy.Should().BeEmpty();
        var bob = await _factory.CreateClientWithKey(ApiTestFactory.BobKey).GetFromJsonAsync<UserDetails>("/api/me");
        bob!.ManagedBy.Should().Equal(ApiTestFactory.AliceUserId);
        bob.Manages.Should().BeEmpty();
        var users = (await admin.GetFromJsonAsync<List<UserDetails>>("/api/users"))!.ToDictionary(u => u.UserId);
        users[ApiTestFactory.AliceUserId].Manages.Should().Equal(ApiTestFactory.BobUserId);
        users[ApiTestFactory.BobUserId].ManagedBy.Should().Equal(ApiTestFactory.AliceUserId);
    }

    [Fact]
    public async Task AddManages_Twice_IsHarmless()
    {
        var admin = await AdminWithBobSeeded();

        await admin.PutAsync(ManagesUrl(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId), null);
        var response = await admin.PutAsync(ManagesUrl(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId), null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var alice = await admin.GetFromJsonAsync<UserDetails>("/api/me");
        alice!.Manages.Should().Equal(ApiTestFactory.BobUserId);
    }

    [Fact]
    public async Task RemoveManages_ByAnAdmin_RemovesIt()
    {
        var admin = await AdminWithBobSeeded();
        await admin.PutAsync(ManagesUrl(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId), null);

        var response = await admin.DeleteAsync(ManagesUrl(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId));
        var again = await admin.DeleteAsync(ManagesUrl(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        var alice = await admin.GetFromJsonAsync<UserDetails>("/api/me");
        alice!.Manages.Should().BeEmpty();
    }

    [Fact]
    public async Task Manages_ForANonAdmin_IsForbidden()
    {
        await AdminWithBobSeeded();
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);

        var put = await bob.PutAsync(ManagesUrl(ApiTestFactory.BobUserId, ApiTestFactory.AliceUserId), null);
        var delete = await bob.DeleteAsync(ManagesUrl(ApiTestFactory.BobUserId, ApiTestFactory.AliceUserId));

        put.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        delete.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var me = await bob.GetFromJsonAsync<UserDetails>("/api/me");
        me!.Manages.Should().BeEmpty();
    }

    [Fact]
    public async Task AddManages_OfYourself_IsRefused()
    {
        var admin = await AdminWithBobSeeded();

        var response = await admin.PutAsync(ManagesUrl(ApiTestFactory.BobUserId, ApiTestFactory.BobUserId), null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("nobody", ApiTestFactory.BobUserId)]
    [InlineData(ApiTestFactory.AliceUserId, "nobody")]
    public async Task AddManages_WithAnUnknownUser_IsNotFound(string managerId, string managedId)
    {
        var admin = await AdminWithBobSeeded();

        var response = await admin.PutAsync(ManagesUrl(managerId, managedId), null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
