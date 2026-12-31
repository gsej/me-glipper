using System.Net.Http.Headers;
using Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Tests.Integration;

/// <summary>
/// Spins up the API in-process (no network, no containers) backed by a throwaway
/// SQLite file, with a known set of API keys. Reusable as-is for a cloned app:
/// change <see cref="ApiKeys"/> / the seeded config and keep the rest.
/// </summary>
public class ApiTestFactory : WebApplicationFactory<Program>
{
    public const string AliceKey = "alice-key";
    public const string BobKey = "bob-key";
    public const string AliceUserId = "alice";
    public const string BobUserId = "bob";

    // carol has no key, so can only sign in.
    private const string ApiKeys =
        """[{"UserId":"alice","Key":"alice-key"},{"UserId":"bob","Key":"bob-key"},{"UserId":"carol","Key":""}]""";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"me-glipper-tests-{Guid.NewGuid():N}.db");

    private readonly string? _initialAdmin;

    // A throwaway key pair; the tests never reach a real push service (see PushDelivery).
    public const string VapidPublicKey =
        "BI-6wBXqBxggXkt-Ar2MfVA7xuDcJ3zeQ0IIWT1TmGt94ddjnaYI3qlU2bn1whB5HYkBlvSmFBWm7Y6SxEezU9A";
    private const string VapidPrivateKey = "YBzT2OQcK-m_JWdJIlMqgtCZNDgFN6ZjfDmPhUVK5h8";

    /// <summary>Stands in for Web Push delivery: records what was sent, answers as told.</summary>
    public FakePushDelivery PushDelivery { get; } = new();

    /// <param name="initialAdmin">The Admin:InitialUser setting; alice by default, null for none.</param>
    public ApiTestFactory(string? initialAdmin = AliceUserId)
    {
        _initialAdmin = initialAdmin;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Added after the app's own sources, so these win over appsettings.json.
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SqliteConnectionString"] = $"Data Source={_dbPath}",
                ["ApiKeys"] = ApiKeys,
                [Api.InitialAdmin.ConfigKey] = _initialAdmin,
                ["Vapid:PublicKey"] = VapidPublicKey,
                ["Vapid:PrivateKey"] = VapidPrivateKey,
                ["Vapid:Subject"] = "mailto:test@example.com",
                // Tests run DoseReminderJob themselves, with their own clock.
                ["Reminders:Enabled"] = "false",
            });
        });
        builder.ConfigureTestServices(services =>
            services.AddSingleton<Api.Push.IPushDelivery>(PushDelivery));
    }

    /// <summary>Creates a client that authenticates as the given API key (null = no key).</summary>
    public HttpClient CreateClientWithKey(string? apiKey)
    {
        var client = CreateClient();
        if (apiKey != null)
        {
            client.DefaultRequestHeaders.Add("X-API-Key", apiKey);
        }
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}
