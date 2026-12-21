using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace ModernBlog.Api.Infrastructure;

/// <summary>
/// Rejects the request with 401 unless <see cref="ICurrentUser"/> resolves an authenticated user.
/// Apply to every authoring/administrative action. Because no real authentication exists yet,
/// outside Development this always rejects (fail closed).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class RequireCurrentUserAttribute : Attribute, IAsyncActionFilter
{
    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var currentUser = context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
        if (currentUser.IsAuthenticated)
        {
            return next();
        }

        context.HttpContext.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger<RequireCurrentUserAttribute>()
            .LogWarning("Rejected unauthenticated request to {Endpoint}", context.ActionDescriptor.DisplayName);

        var problem = context.HttpContext.RequestServices
            .GetRequiredService<ProblemDetailsFactory>()
            .CreateProblemDetails(
                context.HttpContext,
                StatusCodes.Status401Unauthorized,
                title: "Authentication required",
                detail: "This operation requires an authenticated user.");

        context.Result = new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status401Unauthorized,
            ContentTypes = { "application/problem+json" }
        };

        return Task.CompletedTask;
    }
}
