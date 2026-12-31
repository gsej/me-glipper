using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>
/// Signing in and out through Keycloak (see <see cref="OidcLogin"/>). The browser navigates to
/// these; they aren't for fetch requests. The callbacks are handled by the authentication
/// middleware. Both are 404 when sign-in isn't configured.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly bool _enabled;

    public AuthController(IConfiguration configuration)
    {
        _enabled = OidcLogin.IsEnabled(configuration);
    }

    [HttpGet("login")]
    public IActionResult Login() =>
        _enabled
            // Persistent: the cookie outlives the browser session, which matters for the phone app.
            ? Challenge(new AuthenticationProperties { RedirectUri = "/", IsPersistent = true },
                OpenIdConnectDefaults.AuthenticationScheme)
            : NotFound();

    /// <summary>Ends this app's session and the Keycloak one.</summary>
    [HttpGet("logout")]
    public IActionResult Logout() =>
        _enabled
            ? SignOut(new AuthenticationProperties { RedirectUri = "/" },
                CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme)
            : NotFound();
}
