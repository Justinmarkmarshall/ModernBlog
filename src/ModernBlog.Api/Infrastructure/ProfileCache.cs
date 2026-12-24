using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using StackExchange.Redis;

namespace ModernBlog.Api.Infrastructure;

internal interface IProfileCache
{
    Task<ExternalProfile?> ReadAsync(string key);
    Task WriteAsync(string key, ExternalProfile profile);
}

internal sealed class ProfileCache(IConfiguration configuration, IdentityTelemetry telemetry) : IProfileCache, IAsyncDisposable
{
    private static readonly JsonSerializerOptions Format = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    private readonly Lazy<Task<ConnectionMultiplexer?>> connection = new(async () =>
    {
        var address = configuration.GetConnectionString("Valkey");
        if (string.IsNullOrWhiteSpace(address) || configuration.GetValue("Bearer:ProfileTtlSeconds", 300) <= 0)
            return null;
        var settings = ConfigurationOptions.Parse(address);
        settings.AbortOnConnectFail = false;
        settings.ConnectRetry = 1;
        settings.ConnectTimeout = 750;
        settings.AsyncTimeout = 750;
        settings.BacklogPolicy = BacklogPolicy.FailFast;
        return await ConnectionMultiplexer.ConnectAsync(settings);
    });

    public static string Key(ExternalKey identity, ClaimsPrincipal principal)
    {
        // Include audience, client, scopes, session and provider-specific claim context.
        var claims = principal.Claims.Where(c => c.Type is not ("exp" or "iat" or "nbf" or "jti"))
            .Select(c => new { c.Type, c.Value, c.ValueType })
            .OrderBy(c => c.Type, StringComparer.Ordinal).ThenBy(c => c.Value, StringComparer.Ordinal);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { identity, claims });
        return "modernblog:profile:v2:" + Convert.ToHexString(SHA256.HashData(bytes));
    }

    public async Task<ExternalProfile?> ReadAsync(string key)
    {
        try
        {
            if (await connection.Value is not { } redis)
            {
                telemetry.CacheResult("disabled");
                return null;
            }
            var value = await redis.GetDatabase().StringGetAsync(key);
            if (!value.HasValue)
            {
                telemetry.CacheResult("miss");
                return null;
            }
            var profile = JsonSerializer.Deserialize<ExternalProfile>((string)value!, Format) ?? throw new JsonException();
            telemetry.CacheResult("hit");
            return profile;
        }
        catch (JsonException)
        {
            telemetry.CacheResult("invalid_entry", failed: true);
        }
        catch (Exception)
        {
            telemetry.CacheResult("unavailable", failed: true);
        }
        return null;
    }

    public async Task WriteAsync(string key, ExternalProfile profile)
    {
        try
        {
            if (await connection.Value is not { } redis) return;
            var ttl = configuration.GetValue("Bearer:ProfileTtlSeconds", 300);
            if (ttl > 0)
                await redis.GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(profile), TimeSpan.FromSeconds(ttl));
        }
        catch (Exception)
        {
            telemetry.CacheResult("write_failed", failed: true);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (connection.IsValueCreated && connection.Value.IsCompletedSuccessfully && await connection.Value is { } redis)
            await redis.DisposeAsync();
    }
}
