using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ModernBlog.Api.Infrastructure;

internal sealed record BearerRollout(string Mode, string[] Schemes)
{
    public bool Enforced => Mode == "Enforced";
}

// Prevent automatic authentication (including ASP.NET's single-scheme default).
// Only the gate may publish a validated principal.
internal sealed class ExplicitSchemes(IOptions<AuthenticationOptions> options)
    : AuthenticationSchemeProvider(options)
{
    public override Task<AuthenticationScheme?> GetDefaultAuthenticateSchemeAsync() =>
        Task.FromResult<AuthenticationScheme?>(null);
}

// Keep both discovery and the advertised JWKS on the configured local origin.
internal sealed class LocalMetadataHandler(Uri issuer) : HttpClientHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.GetLeftPart(UriPartial.Authority) != issuer.GetLeftPart(UriPartial.Authority))
            throw new HttpRequestException("Local metadata must stay on the issuer origin.");
        return base.SendAsync(request, cancellationToken);
    }
}

internal static class BlogAuthentication
{
    public static void AddBlogAuthentication(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IdentityTelemetry>();
        services.AddScoped<IExternalIdentityResolver, ExternalIdentityResolver>();
        services.AddScoped<RequestIdentity>();
        services.AddScoped<ProfileEnricher>();
        services.AddScoped<UserInfoClient>();
        services.AddSingleton<IProfileCache, ProfileCache>();
        services.AddHttpClient("UserInfo", (sp, client) =>
        {
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(
                sp.GetRequiredService<IConfiguration>().GetValue("Bearer:UserInfoTimeoutSeconds", 3), 1, 10));
            client.MaxResponseContentBufferSize = 65536;
        }).RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(() =>
            new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<IAuthenticationSchemeProvider, ExplicitSchemes>();
        var authentication = services.AddAuthentication();
        builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication.JwtBearer", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.IdentityModel", LogLevel.None);

        var schemes = new List<string>();
        foreach (var item in builder.Configuration.GetSection("Bearer:Providers").GetChildren())
        {
            if (!item.GetValue("Enabled", true)) continue;
            var issuer = item["Issuer"];
            var audience = item["Audience"];
            var scope = item["Scope"];
            var localHttp = item.GetValue<bool>("AllowInsecureLocalhost");
            if (!Uri.TryCreate(issuer, UriKind.Absolute, out var uri)
                || (localHttp
                    ? !builder.Environment.IsDevelopment() || uri.Scheme != "http" || !uri.IsLoopback
                        || uri.Host is not ("localhost" or "127.0.0.1" or "[::1]")
                    : uri.Scheme != "https")
                || uri.UserInfo.Length + uri.Query.Length + uri.Fragment.Length != 0
                || string.IsNullOrWhiteSpace(audience) || string.IsNullOrWhiteSpace(scope)
                || scope.Any(char.IsWhiteSpace))
                throw new InvalidOperationException("Each bearer provider requires an HTTPS issuer, API audience and access-only scope.");

            schemes.Add(item.Key);
            authentication.AddJwtBearer(item.Key, options =>
            {
                options.Authority = issuer;
                if (localHttp)
                {
                    options.RequireHttpsMetadata = false;
                    options.BackchannelHttpHandler = new LocalMetadataHandler(uri)
                    {
                        AllowAutoRedirect = false,
                        UseProxy = false
                    };
                }
                options.MapInboundClaims = false;
                options.SaveToken = false;
                options.IncludeErrorDetails = false;
                options.RefreshOnIssuerKeyNotFound = true;
                options.TokenValidationParameters = new()
                {
                    RequireSignedTokens = true,
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ValidateIssuer = true,
                    // Discovery must never expand the configured issuer allowlist.
                    IssuerValidator = (value, _, _) => value == issuer
                        ? value : throw new SecurityTokenInvalidIssuerException(),
                    ValidateAudience = true,
                    ValidAudience = audience,
                    IgnoreTrailingSlashWhenValidatingAudience = false,
                    RequireExpirationTime = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    ValidTypes = ["JWT", "at+jwt", "application/at+jwt"]
                };
                // Discovery outages must not turn report-only requests into 500s.
                options.Events.OnAuthenticationFailed = context =>
                {
                    context.Fail(context.Exception);
                    return Task.CompletedTask;
                };
                options.Events.OnTokenValidated = context =>
                {
                    var claims = context.Principal!.Claims.ToArray();
                    var subjects = claims.Where(c => c.Type == "sub").ToArray();
                    var issuers = claims.Where(c => c.Type == "iss").ToArray();
                    if (issuers.Length != 1 || issuers[0].Value != issuer)
                        context.Fail("invalid_issuer");
                    else if (subjects.Length != 1 || subjects[0].ValueType != System.Security.Claims.ClaimValueTypes.String
                        || string.IsNullOrWhiteSpace(subjects[0].Value))
                        context.Fail("missing_subject");
                    else if (claims.Any(c => (c.Type == "token_use" && c.Value != "access")
                        || (c.Type == "typ" && c.Value != "Bearer"))
                        || !claims.Any(c => c.Type is "scp" or "scope" && c.Value.Split(' ').Contains(scope)))
                        context.Fail("wrong_token_use");
                    return Task.CompletedTask;
                };
            });
        }

        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var mode = sp.GetRequiredService<IConfiguration>()["Bearer:Mode"]
                ?? (env.IsDevelopment() ? "Disabled" : "Enforced");
            if (mode switch
            {
                "Disabled" => !env.IsDevelopment(),
                "ReportOnly" => !(env.IsDevelopment() || env.IsEnvironment("Testing")) || schemes.Count == 0,
                "Enforced" => false,
                _ => true
            }) throw new InvalidOperationException("Invalid bearer mode, environment or missing report-only providers.");
            return new BearerRollout(mode, schemes.ToArray());
        });
    }
}

internal sealed class BearerGate(RequestDelegate next, BearerRollout rollout, ILogger<BearerGate> logger)
{
    private static readonly Meter Meter = new("ModernBlog.Authentication");
    private static readonly Counter<long> Attempts = Meter.CreateCounter<long>("modernblog.authentication.attempts");

    public async Task InvokeAsync(HttpContext context)
    {
        var required = context.GetEndpoint()?.Metadata.GetMetadata<RequireCurrentUserAttribute>() != null;
        var supplied = context.Request.Headers.ContainsKey("Authorization");
        if (rollout.Mode == "Disabled" || !context.Request.Path.StartsWithSegments("/api")
            || (!required && !supplied))
        {
            await next(context);
            return;
        }

        var reason = supplied ? "invalid_token" : "missing_token";
        if (supplied && context.Request.Headers.Authorization.Count == 1)
        {
            foreach (var scheme in rollout.Schemes)
            {
                var result = await context.AuthenticateAsync(scheme);
                if (result.Succeeded)
                {
                    Record("success");
                    var identity = context.RequestServices.GetRequiredService<RequestIdentity>();
                    await identity.ResolveAsync(context, scheme, result.Principal!);
                    if (rollout.Enforced)
                    {
                        if (identity.IsAuthenticated) context.User = result.Principal!;
                        else if (required)
                        {
                            await Results.Problem(statusCode: 503, title: "Identity service unavailable").ExecuteAsync(context);
                            return;
                        }
                    }
                    await next(context);
                    return;
                }

                var failure = Classify(result.Failure);
                if (reason == "invalid_token" || failure is not ("invalid_signature" or "invalid_token"))
                    reason = failure;
            }
        }

        Record(reason);
        logger.LogWarning("Bearer authentication failed in {Mode} with {Reason}", rollout.Mode, reason);
        if (required && rollout.Enforced)
        {
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await Results.Problem(statusCode: 401, title: "Authentication required").ExecuteAsync(context);
            return;
        }
        await next(context);
    }

    private void Record(string reason) => Attempts.Add(1,
        new KeyValuePair<string, object?>("mode", rollout.Mode),
        new KeyValuePair<string, object?>("result", reason == "success" ? "success" : "failure"),
        new KeyValuePair<string, object?>("reason", reason));

    private static string Classify(Exception? error) => error switch
    {
        SecurityTokenInvalidSignatureException or SecurityTokenSignatureKeyNotFoundException
            or SecurityTokenInvalidAlgorithmException => "invalid_signature",
        SecurityTokenInvalidIssuerException => "invalid_issuer",
        SecurityTokenInvalidAudienceException => "invalid_audience",
        SecurityTokenExpiredException => "expired",
        SecurityTokenNotYetValidException => "not_yet_valid",
        SecurityTokenNoExpirationException => "missing_expiration",
        SecurityTokenInvalidTypeException => "wrong_token_use",
        { Message: "invalid_issuer" } => "invalid_issuer",
        { Message: "missing_subject" } => "missing_subject",
        { Message: "wrong_token_use" } => "wrong_token_use",
        _ => "invalid_token"
    };
}
