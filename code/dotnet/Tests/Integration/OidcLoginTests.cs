using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Web;
using Api.Controllers;
using Api.Controllers.Models;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Tests.Integration;

/// <summary>
/// Signing in through Keycloak, end to end: only Keycloak's own HTTP answers are faked, with
/// tokens signed by a test key.
/// </summary>
public class OidcLoginTests : IDisposable
{
    private const string Issuer = "https://keycloak.test/realms/gsej";

    // With the marker that keeps the frontend's service worker out of it.
    private const string CallbackUrl = "https://localhost/api/auth/callback?ngsw-bypass=1";

    private readonly ApiTestFactory _factory = new();
    private readonly FakeKeycloak _keycloak = new();
    private readonly WebApplicationFactory<Api.Program> _app;

    public OidcLoginTests()
    {
        _app = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Oidc:Authority", Issuer);
            builder.UseSetting("Oidc:ClientId", "me-glipper");
            builder.UseSetting("Oidc:ClientSecret", "test-secret");
            builder.ConfigureTestServices(services =>
                services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
                {
                    options.Configuration = _keycloak.Configuration;
                    options.BackchannelHttpHandler = _keycloak;
                }));
        });
    }

    public void Dispose()
    {
        _app.Dispose();
        _factory.Dispose();
    }

    /// <summary>A browser: keeps cookies, on https because the cookies are Secure.</summary>
    private HttpClient Browser() => _app.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private HttpClient WithKey(string key)
    {
        var client = Browser();
        client.DefaultRequestHeaders.Add("X-API-Key", key);
        return client;
    }

    /// <summary>Signs in as the given Keycloak user and returns the callback's response.</summary>
    private async Task<HttpResponseMessage> SignIn(HttpClient browser, string subject, string username)
    {
        var challenge = await browser.GetAsync("/api/auth/login");
        challenge.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var query = HttpUtility.ParseQueryString(challenge.Headers.Location!.Query);
        query["redirect_uri"].Should().Be(CallbackUrl);
        query["code_challenge_method"].Should().Be("S256");

        _keycloak.SetNextUser(subject, username, query["nonce"]!);
        return await browser.PostAsync(CallbackUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "test-code",
            ["state"] = query["state"]!,
        }));
    }

    [Fact]
    public async Task SignIn_GivesASessionAsTheUserWithThatName()
    {
        await WithKey(ApiTestFactory.AliceKey).PostAsJsonAsync("/api/dose",
            new CreateDoseRequest(new DateTime(2025, 1, 15), "Semaglutide", 1.0m));
        var browser = Browser();

        var response = await SignIn(browser, "sub-alice", "alice");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Be("/");
        // Keycloak refuses the code unless this is the address it was sent to.
        HttpUtility.ParseQueryString(_keycloak.LastTokenRequest)["redirect_uri"].Should().Be(CallbackUrl);
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-me-glipper="));
        cookie.Should().ContainEquivalentOf("httponly").And.ContainEquivalentOf("secure")
            .And.ContainEquivalentOf("samesite=lax").And.ContainEquivalentOf("expires=");
        var me = await browser.GetFromJsonAsync<MeDetails>("/api/me");
        me!.UserId.Should().Be("alice");
        me.IsAdmin.Should().BeTrue();
        var doses = await browser.GetFromJsonAsync<DosesCollection>("/api/doses");
        doses!.DoseRecords!.Should().ContainSingle();
    }

    [Fact]
    public async Task SignIn_ByAnExistingManagedUser_KeepsTheirDataAndManager()
    {
        var bobByKey = WithKey(ApiTestFactory.BobKey);
        await bobByKey.PostAsJsonAsync("/api/dose", new CreateDoseRequest(new DateTime(2025, 1, 15), "Semaglutide", 1.0m));
        var admin = WithKey(ApiTestFactory.AliceKey);
        await admin.PutAsync("/api/users/alice/manages/bob", null);
        var browser = Browser();

        await SignIn(browser, "sub-bob", "bob");

        var me = await browser.GetFromJsonAsync<MeDetails>("/api/me");
        me!.UserId.Should().Be("bob");
        me.IsAdmin.Should().BeFalse();
        me.ManagedBy.Should().Equal("alice");
        var doses = await browser.GetFromJsonAsync<DosesCollection>("/api/doses");
        doses!.DoseRecords!.Should().ContainSingle();
        (await admin.GetFromJsonAsync<List<UserDetails>>("/api/users"))!.Should().HaveCount(2);
    }

    [Fact]
    public async Task SignIn_ByAnUnknownUser_CreatesThem()
    {
        var browser = Browser();

        await SignIn(browser, "sub-carol", "carol");

        var me = await browser.GetFromJsonAsync<MeDetails>("/api/me");
        me!.UserId.Should().Be("carol");
        me.IsAdmin.Should().BeFalse();
    }

    [Fact]
    public async Task SignIn_AfterARenameInKeycloak_IsStillTheSameUser()
    {
        await SignIn(Browser(), "sub-bob", "bob");
        var browser = Browser();

        await SignIn(browser, "sub-bob", "robert");

        (await browser.GetFromJsonAsync<MeDetails>("/api/me"))!.UserId.Should().Be("bob");
    }

    [Fact]
    public async Task SignIn_AsAUserLinkedToSomeoneElse_IsRefused()
    {
        await SignIn(Browser(), "sub-alice", "alice");
        var browser = Browser();

        var response = await SignIn(browser, "sub-impostor", "alice");

        response.Headers.Location!.ToString().Should().Be("/?signin=failed");
        (await browser.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Callback_WithoutAValidState_Fails()
    {
        var response = await Browser().PostAsync("/api/auth/callback",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = "x", ["state"] = "forged" }));

        response.Headers.Location!.ToString().Should().Be("/?signin=failed");
    }

    [Fact]
    public async Task ApiKey_WinsOverTheSession_AndAWrongOneIsRefused()
    {
        var browser = Browser();
        await SignIn(browser, "sub-alice", "alice");

        browser.DefaultRequestHeaders.Add("X-API-Key", ApiTestFactory.BobKey);
        (await browser.GetFromJsonAsync<MeDetails>("/api/me"))!.UserId.Should().Be("bob");

        browser.DefaultRequestHeaders.Remove("X-API-Key");
        browser.DefaultRequestHeaders.Add("X-API-Key", "wrong");
        (await browser.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ActingAs_WorksWithASession_OnlyForAManagedUser()
    {
        await WithKey(ApiTestFactory.BobKey).GetAsync("/api/me");
        var browser = Browser();
        await SignIn(browser, "sub-alice", "alice");
        browser.DefaultRequestHeaders.Add("X-Act-As", "bob");

        (await browser.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await WithKey(ApiTestFactory.AliceKey).PutAsync("/api/users/alice/manages/bob", null);
        var me = await browser.GetFromJsonAsync<MeDetails>("/api/me");
        me!.UserId.Should().Be("bob");
        me.RealUserId.Should().Be("alice");
    }

    [Fact]
    public async Task SignOut_EndsTheSessionHereAndInKeycloak()
    {
        var browser = Browser();
        await SignIn(browser, "sub-alice", "alice");

        var response = await browser.GetAsync("/api/auth/logout");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith($"{Issuer}/logout");
        var query = HttpUtility.ParseQueryString(response.Headers.Location.Query);
        query["post_logout_redirect_uri"].Should().Be("https://localhost/api/auth/signed-out?ngsw-bypass=1");
        query["id_token_hint"].Should().NotBeNullOrEmpty();
        (await browser.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Backup_KeepsTheKeycloakLink()
    {
        var browser = Browser();
        await SignIn(browser, "sub-alice", "alice");
        var admin = WithKey(ApiTestFactory.AliceKey);
        var backup = (await admin.GetFromJsonAsync<Backup>("/api/backup"))!;
        backup.Users!.Single().oidcSubject.Should().Be("sub-alice");

        // One from before links existed keeps the current link; so does an ordinary one.
        var old = backup with { Users = [new User("alice", true)] };
        (await admin.PostAsJsonAsync("/api/backup/restore", old)).EnsureSuccessStatusCode();
        (await browser.GetFromJsonAsync<MeDetails>("/api/me"))!.UserId.Should().Be("alice");
        (await admin.PostAsJsonAsync("/api/backup/restore", backup)).EnsureSuccessStatusCode();
        (await browser.GetFromJsonAsync<MeDetails>("/api/me"))!.UserId.Should().Be("alice");
    }

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/logout")]
    public async Task WithoutOidcSettings_SigningInIsNotFound(string url)
    {
        var response = await _factory.CreateClient().GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>Answers the token request with an ID token for the user set by the test.</summary>
    private sealed class FakeKeycloak : HttpMessageHandler
    {
        private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };
        private string _idToken = "";

        public OpenIdConnectConfiguration Configuration { get; }

        /// <summary>The form body of the last token request.</summary>
        public string LastTokenRequest { get; private set; } = "";

        public FakeKeycloak()
        {
            Configuration = new OpenIdConnectConfiguration
            {
                Issuer = Issuer,
                AuthorizationEndpoint = $"{Issuer}/auth",
                TokenEndpoint = $"{Issuer}/token",
                EndSessionEndpoint = $"{Issuer}/logout",
            };
            Configuration.SigningKeys.Add(_key);
        }

        public void SetNextUser(string subject, string username, string nonce) =>
            _idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = "me-glipper",
                Expires = DateTime.UtcNow.AddMinutes(5),
                Subject = new ClaimsIdentity([
                    new Claim("sub", subject), new Claim("preferred_username", username), new Claim("nonce", nonce),
                ]),
                SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
            });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastTokenRequest = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { access_token = "a", token_type = "Bearer", expires_in = 300, id_token = _idToken }),
            };
        }
    }
}
