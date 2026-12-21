using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ModernBlog.IntegrationTests.Api;

/// <summary>
/// Guards the API contract. The frontend's TypeScript types are generated from
/// <c>src/ModernBlog.Frontend/openapi/openapi.json</c>; this test fails when the API's live OpenAPI document no longer
/// matches that snapshot, so a backend change can't silently drift from the client types.
/// Regenerate after an intentional API change with:
/// <c>$env:UPDATE_OPENAPI_SNAPSHOT=1; dotnet test --filter OpenApiContractTests</c>, then <c>npm run api:types</c> in the frontend.
/// </summary>
public sealed class OpenApiContractTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [Fact]
    public async Task CommittedSnapshot_MatchesTheLiveOpenApiDocument()
    {
        var live = JsonNode.Parse(await factory.CreateClient().GetStringAsync("/openapi/v1.json"))!.AsObject();

        // "servers" echoes the request host, which differs between environments.
        live.Remove("servers");

        var snapshotPath = Path.Combine(FindRepositoryRoot(), "src", "ModernBlog.Frontend", "openapi", "openapi.json");

        if (Environment.GetEnvironmentVariable("UPDATE_OPENAPI_SNAPSHOT") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
            await File.WriteAllTextAsync(snapshotPath, live.ToJsonString(WriteOptions).ReplaceLineEndings("\n") + "\n");
            return;
        }

        Assert.True(File.Exists(snapshotPath), $"Missing OpenAPI snapshot at {snapshotPath}. Generate it with UPDATE_OPENAPI_SNAPSHOT=1.");
        var snapshot = JsonNode.Parse(await File.ReadAllTextAsync(snapshotPath))!;

        Assert.True(
            JsonNode.DeepEquals(snapshot, live),
            "The API's OpenAPI document differs from src/ModernBlog.Frontend/openapi/openapi.json. If the change is intentional, run " +
            "`$env:UPDATE_OPENAPI_SNAPSHOT=1; dotnet test --filter OpenApiContractTests` and then `npm run api:types` in the frontend.");
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ModernBlog.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not locate the repository root (ModernBlog.slnx).");
    }
}
