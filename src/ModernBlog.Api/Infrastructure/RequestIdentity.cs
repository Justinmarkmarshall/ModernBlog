using System.Data.Common;
using System.Diagnostics;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace ModernBlog.Api.Infrastructure;

// Resolution is identical in both modes. Only Enforced publishes this as ICurrentUser.
internal sealed class RequestIdentity(IExternalIdentityResolver resolver, ProfileEnricher enricher,
    IdentityTelemetry telemetry) : ICurrentUser
{
    public string? UserId { get; private set; }
    public bool IsAuthenticated => UserId != null;
    public ExternalProfile? Profile { get; private set; }

    public async Task ResolveAsync(HttpContext context, string scheme, ClaimsPrincipal principal)
    {
        var start = Stopwatch.GetTimestamp();
        // FindFirst is case-insensitive. Only the exact validated JWT claim names are valid here.
        var key = new ExternalKey(principal.Claims.Single(c => c.Type == "iss").Value,
            principal.Claims.Single(c => c.Type == "sub").Value);
        try
        {
            var result = await resolver.ResolveAsync(key, context.RequestAborted);
            UserId = result.UserId;
            telemetry.ResolutionResult(result.Created ? "created" : "resolved", start);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            telemetry.ResolutionResult(error switch
            {
                DbException => "database_unavailable",
                DbUpdateException => "persistence_failed",
                _ => "resolution_failed"
            }, start, failed: true);
            return;
        }

        Profile = await enricher.EnrichAsync(context, scheme, key, principal);
    }
}
