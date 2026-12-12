using Api.DataAccess;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Api.Filters;

/// <summary>
/// Answers 403 unless the caller is an admin. An action filter, so it always runs after
/// <see cref="ApiKeyAuthFilter"/> (an authorization filter) has identified the caller.
/// Admin endpoints are always refused while acting as a managed user, so acting as an admin
/// never grants admin rights.
/// </summary>
public class AdminFilter : IAsyncActionFilter
{
    private readonly UserRepository _userRepository;

    public AdminFilter(UserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.HttpContext.Items.ContainsKey(ApiKeyAuthFilter.RealUserIdKeyname))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        var userId = context.HttpContext.Items[ApiKeyAuthFilter.UserIdKeyname] as string;
        var user = userId == null ? null : await _userRepository.GetByIdAsync(userId);
        if (user is not { IsAdmin: true })
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        await next();
    }
}
