using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ModernBlog.Api.Infrastructure;
using ModernBlog.Api.Posts;
using ModernBlog.Core.Markdown;
using ModernBlog.Core.Persistence;

if (args.Length > 0 && args[0] is "legacy-author" or "migrate-existing")
{
    Environment.ExitCode = await LegacyAuthor.RunAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddBlogAuthentication();

// Posts share the database file used by the Blazor app. The migrations live in ModernBlog.Core.
builder.Services.AddDbContext<BlogDbContext>((services, options) =>
    options.UseSqlite(GetConnectionString(services.GetRequiredService<IConfiguration>()), b => b.MigrationsAssembly("ModernBlog.Core")));

builder.Services.AddSingleton<IMarkdownRenderer, MarkdownRenderer>();
builder.Services.AddScoped<PostService>();

// Evaluate the final host configuration when resolving the scoped identity.
builder.Services.AddScoped<ICurrentUser>(services =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var rollout = services.GetRequiredService<BearerRollout>();
    if (rollout.Enforced) return services.GetRequiredService<RequestIdentity>();
    return services.GetRequiredService<IHostEnvironment>().IsDevelopment()
        && configuration.GetValue<bool>("Development:EnableCurrentUser")
        ? new DevelopmentCurrentUser(configuration)
        : new AnonymousCurrentUser();
});

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// OpenAPI schema generation reads the HTTP JSON options, not the MVC ones; without this the published
// contract would describe enums as integers while the API actually emits strings.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<BlogDbContext>("database", tags: ["ready"]);

var app = builder.Build();
app.Services.GetRequiredService<BearerRollout>();

// Fail fast at startup rather than on the first request.
GetConnectionString(app.Configuration);

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    MigrateDatabase(app);
}

if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Development:EnableCurrentUser")
    && string.IsNullOrWhiteSpace(app.Configuration["Development:UserId"]))
{
    app.Logger.LogWarning("Development:UserId is not set; the development identity is unavailable.");
}
else if (app.Environment.IsDevelopment() && !app.Configuration.GetValue<bool>("Development:EnableCurrentUser")
    && !string.IsNullOrWhiteSpace(app.Configuration["Development:UserId"]))
{
    app.Logger.LogWarning("Development:UserId is configured, but Development:EnableCurrentUser is not enabled; the development identity is disabled.");
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<BearerGate>();

if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Development:EnableOpenApi"))
{
    app.MapOpenApi();
}

app.MapControllers();

// Liveness: no dependency checks, so a slow or locked database never causes a restart.
app.MapHealthChecks("/health", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") });

app.Run();

static string GetConnectionString(IConfiguration configuration) =>
    configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

static void MigrateDatabase(WebApplication app)
{
    var dataSource = new SqliteConnectionStringBuilder(GetConnectionString(app.Configuration)).DataSource;
    if (!string.IsNullOrEmpty(dataSource) && !dataSource.Contains(":memory:", StringComparison.OrdinalIgnoreCase))
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.Migrate();
}

// Exposed so integration tests can host the API with WebApplicationFactory<Program>.
public partial class Program;
