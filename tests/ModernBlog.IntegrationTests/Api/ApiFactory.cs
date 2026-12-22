extern alias ModernBlogApi;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModernBlog.Api.Infrastructure;

namespace ModernBlog.IntegrationTests.Api;

/// <summary>
/// Hosts ModernBlog.Api against a throw-away SQLite file with migrations applied at startup.
/// By default the caller identity comes from an <c>X-Test-User</c> header so tests can act as several users;
/// pass <c>useRealCurrentUser</c> to exercise the production wiring of <see cref="ICurrentUser"/> instead.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<ModernBlogApi::Program>
{
    public const string UserHeader = "X-Test-User";

    private readonly string _environment;
    private readonly bool _useRealCurrentUser;
    private readonly string? _developmentUserId;
    private readonly bool? _enableCurrentUser;
    private readonly bool? _enableOpenApi;

    // xunit requires a class fixture to have exactly one public (parameterless) constructor.
    public ApiFactory() : this("Development", false, null, null, true)
    {
    }

    private ApiFactory(string environment, bool useRealCurrentUser, string? developmentUserId, bool? enableCurrentUser, bool? enableOpenApi)
    {
        _environment = environment;
        _useRealCurrentUser = useRealCurrentUser;
        _developmentUserId = developmentUserId;
        _enableCurrentUser = enableCurrentUser;
        _enableOpenApi = enableOpenApi;
    }

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"modernblog-api-{Guid.NewGuid():N}.db");

    public static ApiFactory Create(string environment, bool useRealCurrentUser = false, string? developmentUserId = null,
        bool? enableCurrentUser = null, bool? enableOpenApi = true) =>
        new(environment, useRealCurrentUser, developmentUserId, enableCurrentUser, enableOpenApi);

    public string ConnectionString => $"Data Source={_databasePath}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        // Never contact the developer's local realm from hosted tests.
        builder.UseSetting("Bearer:Providers:Keycloak:Enabled", "false");
        if (_environment == "Development") builder.UseSetting("Bearer:Mode", "Disabled");

        // Added last so it outranks every other source, including an ambient
        // ConnectionStrings__DefaultConnection environment variable pointing at a real database.
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = ConnectionString,
                ["Database:MigrateOnStartup"] = "true",
                ["Logging:LogLevel:Default"] = "Warning",
                ["Development:UserId"] = _developmentUserId,
                ["Development:EnableCurrentUser"] = _enableCurrentUser?.ToString(),
                ["Development:EnableOpenApi"] = _enableOpenApi?.ToString()
            };

            configuration.AddInMemoryCollection(settings);

            // Runs while the app is being built, i.e. before startup migrations can touch any database.
            EnsureIsolated(configuration.Build().GetConnectionString("DefaultConnection"));
        });

        if (!_useRealCurrentUser)
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpContextAccessor();
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser, HeaderCurrentUser>();
            });
        }
    }

    /// <summary>Throws unless the SQLite connection string points at a file inside the OS temp directory.</summary>
    public static void EnsureIsolated(string? connectionString)
    {
        var dataSource = new SqliteConnectionStringBuilder(connectionString ?? string.Empty).DataSource;
        var tempRoot = Path.GetFullPath(Path.GetTempPath());

        if (!IsInside(tempRoot, dataSource))
        {
            throw new InvalidOperationException(
                $"Refusing to run API tests against '{dataSource}': test databases must live under '{tempRoot}'.");
        }
    }

    private static bool IsInside(string root, string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false; // e.g. ":memory:" or malformed paths are not temp files
        }
    }

    public HttpClient CreateClientAs(string? userId)
    {
        var client = CreateClient();
        if (userId is not null)
        {
            client.DefaultRequestHeaders.Add(UserHeader, userId);
        }

        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
        {
            return;
        }

        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _databasePath, _databasePath + "-wal", _databasePath + "-shm" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private sealed class HeaderCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
    {
        public string? UserId { get; } = accessor.HttpContext?.Request.Headers[UserHeader].FirstOrDefault();

        public bool IsAuthenticated => !string.IsNullOrEmpty(UserId);
    }
}
