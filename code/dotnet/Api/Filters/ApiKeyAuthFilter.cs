using System.Text.Json;
using Api.DataAccess;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Api.Filters;

public record ApiKey(string UserId, string Key);

/// <summary>
/// Parses and validates the API keys from configuration once, at startup. Registered as a
/// singleton and resolved during app startup so a bad <c>ApiKeys</c> config (missing, invalid
/// JSON, or duplicate key values) fails the deploy immediately rather than surfacing as a
/// runtime error on a request. Users needn't have a key: one with no entry, or a blank key, can
/// only sign in.
/// </summary>
public class ApiKeyStore
{
    public IReadOnlyList<ApiKey> Keys { get; }

    public ApiKeyStore(IConfiguration configuration)
    {
        var apiKeysJson = configuration["ApiKeys"]
                          ?? throw new InvalidOperationException("ApiKeys configuration is missing.");

        var keys = JsonSerializer.Deserialize<List<ApiKey>>(apiKeysJson)
                   ?? throw new InvalidOperationException("ApiKeys configuration is invalid.");

        // A blank key is no key. Dropped here so it can never match, and so several users can have one.
        keys = keys.Where(k => !string.IsNullOrWhiteSpace(k.Key)).ToList();

        // A key value shared by more than one entry is ambiguous — a request presenting it
        // could resolve to different users. Reject it here rather than letting SingleOrDefault
        // throw (a 500) on the unlucky request that happens to present the duplicated value.
        var duplicate = keys.GroupBy(k => k.Key).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null)
        {
            throw new InvalidOperationException(
                $"ApiKeys configuration contains a duplicate key value ('{duplicate.Key}'); each API key must be unique.");
        }

        Keys = keys;
    }
}

/// <summary>
/// Identifies the caller, from the <c>X-API-Key</c> header if there is one and otherwise from the
/// session cookie of a Keycloak sign-in (<see cref="OidcLogin"/>), and puts their id in
/// <c>HttpContext.Items[UserId]</c>, which every controller uses. With an <c>X-Act-As</c> header
/// naming a user the caller manages, <c>UserId</c> is that user instead and <c>RealUserId</c>
/// is the caller, so the whole API works as the managed user; acting as anyone else is a 403.
/// </summary>
public class ApiKeyAuthFilter : IAsyncAuthorizationFilter
{
    public const string UserIdKeyname = "UserId";

    /// <summary>Set (to the caller's own user) only while acting as a managed user.</summary>
    public const string RealUserIdKeyname = "RealUserId";

    public const string ActAsHeaderName = "X-Act-As";

    private const string ApiKeyHeaderName = "X-API-Key";
    private readonly ApiKeyStore _apiKeyStore;
    private readonly UserRepository _userRepository;

    public ApiKeyAuthFilter(ApiKeyStore apiKeyStore, UserRepository userRepository)
    {
        _apiKeyStore = apiKeyStore;
        _userRepository = userRepository;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var callerId = await GetCallerIdAsync(context.HttpContext);
        if (callerId == null)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        var actAs = context.HttpContext.Request.Headers[ActAsHeaderName].ToString();
        if (string.IsNullOrEmpty(actAs) || actAs == callerId)
        {
            context.HttpContext.Items[UserIdKeyname] = callerId;
            return;
        }

        // Only the caller's own relationships count, so there are no chains.
        if (!await _userRepository.ManagesAsync(callerId, actAs))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        context.HttpContext.Items[UserIdKeyname] = actAs;
        context.HttpContext.Items[RealUserIdKeyname] = callerId;
    }

    /// <summary>The caller's UserId, whose row in Users is sure to exist, or null.</summary>
    private async Task<string?> GetCallerIdAsync(HttpContext httpContext)
    {
        // A key that is sent decides who the caller is, so a wrong one is refused even with a
        // valid cookie. A blank one is the same as none.
        var providedApiKey = httpContext.Request.Headers[ApiKeyHeaderName].ToString();
        if (!string.IsNullOrWhiteSpace(providedApiKey))
        {
            var matchingApiKey = _apiKeyStore.Keys.FirstOrDefault(apiKey => apiKey.Key == providedApiKey);
            if (matchingApiKey == null)
                return null;

            await _userRepository.EnsureExistsAsync(matchingApiKey.UserId);
            return matchingApiKey.UserId;
        }

        // The sign-in linked the Keycloak user to a row. Looking it up each time means a session
        // ends if that user is deleted.
        var subject = httpContext.User.FindFirst(OidcLogin.SubjectClaim)?.Value;
        return subject == null ? null : (await _userRepository.GetByOidcSubjectAsync(subject))?.UserId;
    }
}
