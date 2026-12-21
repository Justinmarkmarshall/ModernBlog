using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using ModernBlog.Api.Posts;

namespace ModernBlog.Api.Infrastructure;

/// <summary>Maps exceptions to RFC 9457 problem details so every error has the same shape.</summary>
public sealed class ApiExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // The client went away; there is nobody to respond to and nothing to report.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            return true;
        }

        var (status, title) = exception switch
        {
            PostNotFoundException => (StatusCodes.Status404NotFound, "Post not found"),
            SlugConflictException => (StatusCodes.Status409Conflict, "Slug already in use"),
            PostForbiddenException => (StatusCodes.Status403Forbidden, "Forbidden"),
            ReservedSlugException => (StatusCodes.Status400BadRequest, "One or more validation errors occurred."),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred")
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogInformation("Request {Method} {Path} failed with {StatusCode}: {Reason}",
                httpContext.Request.Method, httpContext.Request.Path, status, exception.Message);
        }

        // A reserved slug is a validation failure, so it uses the same shape as model-binding errors.
        ProblemDetails problem = exception is ReservedSlugException reserved
            ? new ValidationProblemDetails(new Dictionary<string, string[]> { ["Slug"] = [reserved.Message] })
            {
                Status = status,
                Title = title
            }
            : new ProblemDetails
            {
                Status = status,
                Title = title,
                // Never leak internals for unexpected errors.
                Detail = status >= StatusCodes.Status500InternalServerError ? null : exception.Message
            };

        if (exception is SlugConflictException conflict)
        {
            problem.Extensions["slug"] = conflict.Slug;
        }

        httpContext.Response.StatusCode = status;

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        });
    }
}
