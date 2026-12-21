using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModernBlog.Core.Persistence;

namespace ModernBlog.IntegrationTests.Api;

public sealed class HostingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    public async Task HealthEndpoints_ReportHealthy(string path)
    {
        var response = await factory.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OpenApiDocument_DescribesEveryEndpoint_AndDocumentsAuthFailure()
    {
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var doc = await response.Content.ReadFromJsonAsync<JsonElement>();
        var paths = doc.GetProperty("paths");

        string[] expected =
        [
            "get /api/posts", "post /api/posts",
            "get /api/posts/{slug}", "put /api/posts/{slug}", "delete /api/posts/{slug}",
            "post /api/posts/{slug}/publish", "post /api/posts/{slug}/unpublish",
            "get /api/drafts", "post /api/markdown/preview", "get /api/me"
        ];
        foreach (var entry in expected)
        {
            var (method, path) = (entry.Split(' ')[0], entry.Split(' ')[1]);
            Assert.True(paths.TryGetProperty(path, out var item), $"missing path {path}");
            Assert.True(item.TryGetProperty(method, out var operation), $"missing {method} {path}");
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("summary").GetString()), $"no summary for {entry}");
        }

        var create = paths.GetProperty("/api/posts").GetProperty("post").GetProperty("responses");
        Assert.True(create.TryGetProperty("201", out _));
        Assert.True(create.TryGetProperty("401", out _));
        Assert.True(create.TryGetProperty("409", out _));
    }

    [Fact]
    public async Task OpenApiDocument_DescribesEnumsAsStrings_MatchingTheWireFormat()
    {
        var doc = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var status = doc.GetProperty("components").GetProperty("schemas").GetProperty("PostStatus");

        Assert.Equal(["Draft", "Published", "Archived"], status.GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Development_WithConfiguredUser_AllowsAuthoringWithoutAnyClientSuppliedIdentity()
    {
        await using var dev = ApiFactory.Create("Development", useRealCurrentUser: true, developmentUserId: "dev-user",
            enableCurrentUser: true);
        var client = dev.CreateClient();

        var created = await client.PostAsJsonAsync("/api/posts", new { title = "t", slug = $"dev-{Guid.NewGuid():N}", markdown = "m" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/drafts")).StatusCode);
    }

    [Fact]
    public async Task Development_WithoutConfiguredUser_StillFailsClosed()
    {
        await using var dev = ApiFactory.Create("Development", useRealCurrentUser: true, enableCurrentUser: true);

        var response = await dev.CreateClient().GetAsync("/api/drafts");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Development", false)]
    [InlineData("Staging", true)]
    public async Task ConfiguredUser_WithoutDevelopmentAndOptIn_CannotAccessDraftsOrAuthor(string environment, bool? enabled)
    {
        await using var app = ApiFactory.Create(environment, useRealCurrentUser: true, developmentUserId: "dev-user",
            enableCurrentUser: enabled);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc, PublishedAtUtc)
                VALUES ({Guid.NewGuid().ToString().ToUpperInvariant()}, 'Draft', 'private-draft', 'secret', 'dev-user', 0,
                    '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00', NULL)
                """);
        }

        var client = app.CreateClient();
        foreach (var row in FailClosedOutsideDevelopmentTests.AuthoringRequests)
        {
            using var request = new HttpRequestMessage(new HttpMethod((string)row[0]), (string)row[1])
            {
                Content = JsonContent.Create(new { title = "t", slug = "s", markdown = "m" })
            };
            request.Headers.Add(ApiFactory.UserHeader, "dev-user");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/posts/private-draft")).StatusCode);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.False(me.GetProperty("isAuthenticated").GetBoolean());
        Assert.False(me.GetProperty("canAuthor").GetBoolean());
    }

    [Theory]
    [InlineData("Development", null, HttpStatusCode.NotFound)]
    [InlineData("Development", false, HttpStatusCode.NotFound)]
    [InlineData("Development", true, HttpStatusCode.OK)]
    [InlineData("Staging", true, HttpStatusCode.NotFound)]
    [InlineData("Production", true, HttpStatusCode.NotFound)]
    public async Task OpenApiDocument_RequiresDevelopmentAndOptIn(string environment, bool? enabled, HttpStatusCode expected)
    {
        await using var app = ApiFactory.Create(environment, enableOpenApi: enabled);

        Assert.Equal(expected, (await app.CreateClient().GetAsync("/openapi/v1.json")).StatusCode);
    }
}

/// <summary>Until authentication exists, everything outside Development must fail closed.</summary>
public sealed class FailClosedOutsideDevelopmentTests : IAsyncLifetime
{
    // Even a configured Development:UserId must be ignored when the environment is not Development.
    private readonly ApiFactory _factory = ApiFactory.Create("Production", useRealCurrentUser: true, developmentUserId: "dev-user",
        enableCurrentUser: true, enableOpenApi: true);
    private readonly string _publishedSlug = $"public-{Guid.NewGuid():N}";
    private readonly string _draftSlug = $"draft-{Guid.NewGuid():N}";

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc, PublishedAtUtc) VALUES
            ({Guid.NewGuid().ToString().ToUpperInvariant()}, 'Public', {_publishedSlug}, 'hello', 'someone', 1, '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00'),
            ({Guid.NewGuid().ToString().ToUpperInvariant()}, 'Draft',  {_draftSlug},     'secret', 'dev-user', 0, '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00', NULL)
            """);
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    public static TheoryData<string, string> AuthoringRequests => new()
    {
        { "GET", "/api/drafts" },
        { "POST", "/api/posts" },
        { "PUT", "/api/posts/anything" },
        { "DELETE", "/api/posts/anything" },
        { "POST", "/api/posts/anything/publish" },
        { "POST", "/api/posts/anything/unpublish" },
        { "POST", "/api/markdown/preview" }
    };

    [Theory]
    [MemberData(nameof(AuthoringRequests))]
    public async Task AuthoringEndpoints_Return401(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = JsonContent.Create(new { title = "t", slug = "s", markdown = "m" })
        };

        // A client-supplied identity header must not grant access either.
        request.Headers.Add(ApiFactory.UserHeader, "dev-user");
        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Drafts_AreNotReadable_EvenByTheirConfiguredAuthor()
    {
        var response = await _factory.CreateClient().GetAsync($"/api/posts/{_draftSlug}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PublishedPosts_RemainPublic()
    {
        var client = _factory.CreateClient();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/posts");
        var slugs = list.EnumerateArray().Select(p => p.GetProperty("slug").GetString()).ToList();

        Assert.Contains(_publishedSlug, slugs);
        Assert.DoesNotContain(_draftSlug, slugs);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/posts/{_publishedSlug}")).StatusCode);
    }

    [Fact]
    public async Task Me_ReportsNoCapabilities_EvenWithIdentityHeaderAndDevUserConfigured()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add(ApiFactory.UserHeader, "dev-user");

        var body = await (await _factory.CreateClient().SendAsync(request)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.False(body.GetProperty("isAuthenticated").GetBoolean());
        Assert.False(body.GetProperty("canAuthor").GetBoolean());
    }

    [Fact]
    public async Task OpenApiDocument_IsNotExposed() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _factory.CreateClient().GetAsync("/openapi/v1.json")).StatusCode);

    [Fact]
    public async Task Health_StaysAvailable() =>
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().GetAsync("/health")).StatusCode);
}
