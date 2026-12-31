using System.Net;
using Api.DataAccess;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Api;

/// <summary>
/// Sign-in through Keycloak (OpenID Connect). The API does the whole exchange and gives the
/// browser an HttpOnly session cookie, so the frontend never sees a token. On only when
/// <c>Oidc:Authority</c> is set; without it (local development) only API keys work.
/// <para>
/// Settings: <c>Oidc:Authority</c> (the realm's issuer URL), <c>Oidc:ClientId</c>,
/// <c>Oidc:ClientSecret</c>, <c>Oidc:TrustedProxy</c> (the reverse proxy's IP address, whose
/// X-Forwarded-* headers are believed) and <c>Oidc:KeysPath</c> (where the keys that encrypt
/// the cookie are kept, so a redeploy doesn't sign everyone out).
/// </para>
/// </summary>
public static class OidcLogin
{
    public const string SubjectClaim = "sub";

    // Everything is under /api/, the only path the reverse proxy sends to the API.
    private const string CallbackPath = "/api/auth/callback";
    private const string SignedOutCallbackPath = "/api/auth/signed-out";

    // Added to both callback URLs: makes the frontend's service worker leave the request to the
    // browser. Passing on Keycloak's POST failed with a 504 in Chrome on Android. The URLs allowed
    // for the client in Keycloak (hosted-keycloak's realm/) must include it.
    private const string BypassServiceWorker = "?ngsw-bypass=1";

    public static bool IsEnabled(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration["Oidc:Authority"]);

    public static void AddOidcLogin(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        if (!IsEnabled(configuration))
            return;

        // Fails the deploy, rather than the first sign-in, if a setting is missing.
        var clientId = Required(configuration, "Oidc:ClientId");
        var clientSecret = Required(configuration, "Oidc:ClientSecret");

        var dataProtection = builder.Services.AddDataProtection().SetApplicationName("me-glipper");
        if (configuration["Oidc:KeysPath"] is { Length: > 0 } keysPath)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        // The proxy terminates TLS. Without its X-Forwarded-Proto the callback URL would be http.
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            if (configuration["Oidc:TrustedProxy"] is { Length: > 0 } proxy)
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }
        });

        builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "__Host-me-glipper";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                // Not sent with requests from other sites, apart from following a link here.
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromDays(30);
                options.SlidingExpiration = true;
            })
            .AddOpenIdConnect(options =>
            {
                options.Authority = configuration["Oidc:Authority"];
                options.ClientId = clientId;
                options.ClientSecret = clientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.CallbackPath = CallbackPath;
                options.SignedOutCallbackPath = SignedOutCallbackPath;
                options.SignedOutRedirectUri = "/";
                // Keep the token's own claim names ("sub", not a long URI).
                options.MapInboundClaims = false;
                options.SaveTokens = true;

                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri += BypassServiceWorker;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToIdentityProviderForSignOut = context =>
                {
                    context.ProtocolMessage.PostLogoutRedirectUri += BypassServiceWorker;
                    return Task.CompletedTask;
                };
                options.Events.OnTokenValidated = LinkUser;
                options.Events.OnTicketReceived = context =>
                {
                    // Signing out of Keycloak needs the ID token; leave the others out of the cookie.
                    var idToken = context.Properties!.GetTokenValue("id_token");
                    context.Properties!.StoreTokens(idToken == null
                        ? []
                        : [new AuthenticationToken { Name = "id_token", Value = idToken }]);
                    return Task.CompletedTask;
                };
                options.Events.OnRemoteFailure = context =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger(typeof(OidcLogin))
                        .LogWarning(context.Failure, "Sign-in failed");
                    context.Response.Redirect("/?signin=failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
    }

    /// <summary>Goes before anything that uses the request's scheme or user.</summary>
    public static void UseOidcLogin(this WebApplication app)
    {
        if (!IsEnabled(app.Configuration))
            return;

        app.UseForwardedHeaders();
        app.UseAuthentication();
    }

    private static async Task LinkUser(TokenValidatedContext context)
    {
        var subject = context.Principal?.FindFirst(SubjectClaim)?.Value;
        var username = context.Principal?.FindFirst("preferred_username")?.Value;
        if (string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(username))
        {
            context.Fail("The ID token has no sub or preferred_username.");
            return;
        }

        var users = context.HttpContext.RequestServices.GetRequiredService<UserRepository>();
        if (await users.LinkOidcSubjectAsync(subject, username) == null)
        {
            context.Fail($"User '{username}' is already linked to a different Keycloak user.");
        }
    }

    private static string Required(IConfiguration configuration, string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{key} must be set when Oidc:Authority is.");
}
