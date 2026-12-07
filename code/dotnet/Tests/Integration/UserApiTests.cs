using System.Net;
using System.Net.Http.Json;
using Api.Controllers;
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
}
