using System.Diagnostics;
using System.Security.Claims;

namespace ModernBlog.Api.Infrastructure;

internal sealed record ExternalProfile(string? Email, bool? EmailVerified, string? DisplayName)
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static ExternalProfile FromToken(ClaimsPrincipal principal)
    {
        string? Value(string name) => Clean(principal.Claims.FirstOrDefault(c => c.Type == name)?.Value);
        var email = Value("email");
        return new(email, email != null && bool.TryParse(Value("email_verified"), out var flag) ? flag : null,
            Value("name") ?? Value("preferred_username"));
    }

    public ExternalProfile FillMissing(ExternalProfile other)
    {
        // A verification flag only describes its own email.
        return new(Email ?? other.Email,
            Email == null ? other.EmailVerified : EmailVerified ?? (Email == other.Email ? other.EmailVerified : null),
            DisplayName ?? other.DisplayName);
    }
}

internal sealed class ProfileEnricher(IProfileCache cache, UserInfoClient client, IdentityTelemetry telemetry)
{
    public async Task<ExternalProfile> EnrichAsync(HttpContext context, string scheme, ExternalKey identity,
        ClaimsPrincipal principal)
    {
        var profile = ExternalProfile.FromToken(principal);
        if (profile is { Email: not null, EmailVerified: not null, DisplayName: not null }) return profile;

        var start = Stopwatch.GetTimestamp();
        try
        {
            var key = ProfileCache.Key(identity, principal);
            var enrichment = await cache.ReadAsync(key);
            if (enrichment == null)
            {
                enrichment = await client.FetchAsync(context, scheme, identity);
                if (enrichment == null) return profile;
                await cache.WriteAsync(key, enrichment);
            }
            return profile.FillMissing(enrichment);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // No exception details from remote systems or personal claims in application logs.
            telemetry.UserInfoResult("enrichment_failed", start);
            return profile;
        }
    }
}
