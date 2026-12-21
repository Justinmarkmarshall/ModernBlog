using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModernBlog.Api.Contracts;
using ModernBlog.Core.Persistence;
using ModernBlog.Core.Posts;

namespace ModernBlog.IntegrationTests.Api;

public sealed class PostsApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Alice = "alice";
    private const string Bob = "bob";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static string NewSlug(string prefix = "post") => $"{prefix}-{Guid.NewGuid():N}";

    private static object Body(string slug, string title = "A title", string markdown = "# Hello", bool? publish = null) =>
        publish is null
            ? new { title, slug, markdown }
            : new { title, slug, markdown, publish };

    private async Task<PostResponse> CreateAsync(string user, string slug, bool publish = false, string markdown = "# Hello")
    {
        var response = await factory.CreateClientAs(user).PostAsJsonAsync("/api/posts", Body(slug, markdown: markdown, publish: publish), Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostResponse>(Json))!;
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.True(problem.TryGetProperty("traceId", out _), "problem details should carry a traceId");
        return problem;
    }

    [Fact]
    public async Task Create_ReturnsCreatedWithLocation_AndDraftIsHiddenFromPublic()
    {
        var slug = NewSlug();

        var response = await factory.CreateClientAs(Alice).PostAsJsonAsync("/api/posts", Body(slug.ToUpperInvariant()), Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.EndsWith($"/api/posts/{slug}", response.Headers.Location!.AbsoluteUri);
        var created = (await response.Content.ReadFromJsonAsync<PostResponse>(Json))!;
        Assert.Equal(slug, created.Slug);
        Assert.Equal(PostStatus.Draft, created.Status);

        var anonymous = factory.CreateClientAs(null);
        await AssertProblemAsync(await anonymous.GetAsync($"/api/posts/{slug}"), HttpStatusCode.NotFound);
        var publicList = await anonymous.GetFromJsonAsync<List<PostSummaryResponse>>("/api/posts", Json);
        Assert.DoesNotContain(publicList!, p => p.Slug == slug);
    }

    [Fact]
    public async Task FullLifecycle_Draft_Publish_Edit_Unpublish_Delete()
    {
        var slug = NewSlug("life");
        var alice = factory.CreateClientAs(Alice);
        var anonymous = factory.CreateClientAs(null);
        await CreateAsync(Alice, slug);

        var drafts = await alice.GetFromJsonAsync<List<PostSummaryResponse>>("/api/drafts", Json);
        Assert.Contains(drafts!, p => p.Slug == slug);
        var asOwner = await alice.GetFromJsonAsync<PostResponse>($"/api/posts/{slug}", Json);
        Assert.True(asOwner!.CanEdit);

        var published = await (await alice.PostAsync($"/api/posts/{slug}/publish", null)).Content.ReadFromJsonAsync<PostResponse>(Json);
        Assert.Equal(PostStatus.Published, published!.Status);
        Assert.NotNull(published.PublishedAtUtc);

        var asPublic = await anonymous.GetFromJsonAsync<PostResponse>($"/api/posts/{slug}", Json);
        Assert.False(asPublic!.CanEdit);
        Assert.Contains(await anonymous.GetFromJsonAsync<List<PostSummaryResponse>>("/api/posts", Json) ?? [], p => p.Slug == slug);
        Assert.DoesNotContain((await alice.GetFromJsonAsync<List<PostSummaryResponse>>("/api/drafts", Json))!, p => p.Slug == slug);

        var newSlug = NewSlug("renamed");
        var edited = await alice.PutAsJsonAsync($"/api/posts/{slug}", Body(newSlug, "Edited"), Json);
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal("Edited", (await edited.Content.ReadFromJsonAsync<PostResponse>(Json))!.Title);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/posts/{slug}")).StatusCode);

        var back = await (await alice.PostAsync($"/api/posts/{newSlug}/unpublish", null)).Content.ReadFromJsonAsync<PostResponse>(Json);
        Assert.Equal(PostStatus.Draft, back!.Status);
        Assert.Null(back.PublishedAtUtc);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/posts/{newSlug}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/posts/{newSlug}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/posts/{newSlug}")).StatusCode);
    }

    [Fact]
    public async Task Create_WithPublishTrue_AppearsInPublicList()
    {
        var slug = NewSlug();
        await CreateAsync(Alice, slug, publish: true);

        var list = await factory.CreateClientAs(null).GetFromJsonAsync<List<PostSummaryResponse>>("/api/posts", Json);

        Assert.Contains(list!, p => p.Slug == slug && p.Status == PostStatus.Published);
    }

    [Fact]
    public async Task InvalidRequests_ReturnValidationProblemDetails()
    {
        var client = factory.CreateClientAs(Alice);

        var response = await client.PostAsJsonAsync("/api/posts", new { title = "", slug = "bad slug", markdown = "" }, Json);

        var errors = (await AssertProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("Title", out _));
        Assert.True(errors.TryGetProperty("Slug", out _));
        Assert.True(errors.TryGetProperty("Markdown", out _));
    }

    [Fact]
    public async Task MalformedJson_ReturnsProblemDetails()
    {
        var content = new StringContent("{ nope", System.Text.Encoding.UTF8, "application/json");

        var response = await factory.CreateClientAs(Alice).PostAsync("/api/posts", content);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DuplicateSlug_Returns409_CaseInsensitively_OnCreateAndUpdate()
    {
        var slug = NewSlug("dup");
        var other = NewSlug("other");
        var alice = factory.CreateClientAs(Alice);
        await CreateAsync(Alice, slug);
        await CreateAsync(Alice, other);

        var create = await factory.CreateClientAs(Bob).PostAsJsonAsync("/api/posts", Body(slug.ToUpperInvariant()), Json);
        var conflict = await AssertProblemAsync(create, HttpStatusCode.Conflict);
        Assert.Equal(slug, conflict.GetProperty("slug").GetString());

        var update = await alice.PutAsJsonAsync($"/api/posts/{other}", Body(slug), Json);
        await AssertProblemAsync(update, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ConcurrentCreatesWithSameSlug_YieldExactlyOneCreated_AndNoServerErrors()
    {
        var slug = NewSlug("race");

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            factory.CreateClientAs(Alice).PostAsJsonAsync("/api/posts", Body(slug), Json)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }

    [Fact]
    public async Task OtherUsers_CannotModifyPublishedPosts_AndCannotSeeDrafts()
    {
        var published = NewSlug("pub");
        var draft = NewSlug("draft");
        await CreateAsync(Alice, published, publish: true);
        await CreateAsync(Alice, draft);
        var bob = factory.CreateClientAs(Bob);

        await AssertProblemAsync(await bob.PutAsJsonAsync($"/api/posts/{published}", Body(published), Json), HttpStatusCode.Forbidden);
        await AssertProblemAsync(await bob.DeleteAsync($"/api/posts/{published}"), HttpStatusCode.Forbidden);
        await AssertProblemAsync(await bob.PostAsync($"/api/posts/{published}/unpublish", null), HttpStatusCode.Forbidden);

        await AssertProblemAsync(await bob.GetAsync($"/api/posts/{draft}"), HttpStatusCode.NotFound);
        await AssertProblemAsync(await bob.DeleteAsync($"/api/posts/{draft}"), HttpStatusCode.NotFound);
        Assert.DoesNotContain((await bob.GetFromJsonAsync<List<PostSummaryResponse>>("/api/drafts", Json))!, p => p.Slug == draft);
    }

    [Fact]
    public async Task ClientSuppliedAuthorId_IsIgnored_AndNeverExposed()
    {
        var slug = NewSlug("author");

        var response = await factory.CreateClientAs(Alice).PostAsJsonAsync(
            "/api/posts", new { title = "t", slug, markdown = "m", authorId = Bob }, Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("authorId", raw, StringComparison.OrdinalIgnoreCase);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        Assert.Equal(Alice, (await db.Posts.SingleAsync(p => p.Slug == slug)).AuthorId);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("[x](javascript:alert(1))")]
    [InlineData("<iframe src=\"https://evil.example\"></iframe>")]
    public async Task StoredXssPayloads_AreSanitisedInPostHtmlAndPreview(string payload)
    {
        var slug = NewSlug("xss");
        var created = await CreateAsync(Alice, slug, publish: true, markdown: $"hello\n\n{payload}");

        var fetched = await factory.CreateClientAs(null).GetFromJsonAsync<PostResponse>($"/api/posts/{slug}", Json);
        var preview = await (await factory.CreateClientAs(Alice).PostAsJsonAsync("/api/markdown/preview", new { markdown = payload }, Json))
            .Content.ReadFromJsonAsync<PreviewMarkdownResponse>(Json);

        foreach (var html in new[] { created.Html, fetched!.Html, preview!.Html })
        {
            var lower = html.ToLowerInvariant();
            Assert.DoesNotContain("<script", lower);
            Assert.DoesNotContain("onerror", lower);
            Assert.DoesNotContain("javascript:", lower);
            Assert.DoesNotContain("<iframe", lower);
        }

        // The raw Markdown is returned untouched; clients must render `html`, never `markdown`.
        Assert.Contains(payload, fetched.Markdown);
    }

    [Fact]
    public async Task PreExistingRows_AreReadableAndEditable_WithoutSchemaChanges()
    {
        // EF Core stores Guid keys as upper-case text, which is how rows written by the Blazor app look.
        var slug = NewSlug("Legacy");
        await ExecuteSqlAsync($"""
            INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc, PublishedAtUtc)
            VALUES ('{Guid.NewGuid().ToString().ToUpperInvariant()}', 'Legacy post', '{slug}', '# Legacy', '{Alice}', 1,
                    '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00')
            """);

        var anonymous = factory.CreateClientAs(null);
        var list = await anonymous.GetFromJsonAsync<List<PostSummaryResponse>>("/api/posts", Json);
        Assert.Contains(list!, p => p.Title == "Legacy post");
        var fetched = await anonymous.GetFromJsonAsync<PostResponse>($"/api/posts/{slug.ToLowerInvariant()}", Json);
        Assert.Contains("<h1", fetched!.Html);

        var update = await factory.CreateClientAs(Alice).PutAsJsonAsync($"/api/posts/{slug}", Body(slug.ToLowerInvariant(), "Legacy edited"), Json);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
    }

    [Fact]
    public async Task Schema_IsUnchanged_PostsTableKeepsItsColumnsAndIndexes()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();

        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(factory.ConnectionString);
        await connection.OpenAsync();
        var names = await ReadNamesAsync(connection, "SELECT name FROM pragma_table_info('posts') ORDER BY name");

        Assert.Equal(
            ["AuthorId", "CreatedAtUtc", "Excerpt", "Id", "Markdown", "PublishedAtUtc", "SeoDescription", "SeoTitle", "Slug", "Status", "Title", "UpdatedAtUtc"],
            names);

        var indexNames = await ReadNamesAsync(connection, "SELECT name FROM pragma_index_list('posts') ORDER BY name");
        Assert.Contains("IX_posts_Slug", indexNames);
        Assert.Contains("IX_posts_Status_PublishedAtUtc", indexNames);
    }

    [Fact]
    public async Task Me_ReportsCapabilityFlagsOnly_AndIsNeverCached()
    {
        var anonymous = await factory.CreateClientAs(null).GetAsync("/api/me");
        var authenticated = await factory.CreateClientAs(Alice).GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, anonymous.StatusCode);
        Assert.Contains("no-store", authenticated.Headers.CacheControl?.ToString());
        var anonymousBody = await anonymous.Content.ReadFromJsonAsync<JsonElement>(Json);
        var authenticatedBody = await authenticated.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.False(anonymousBody.GetProperty("isAuthenticated").GetBoolean());
        Assert.False(anonymousBody.GetProperty("canAuthor").GetBoolean());
        Assert.True(authenticatedBody.GetProperty("isAuthenticated").GetBoolean());
        Assert.True(authenticatedBody.GetProperty("canAuthor").GetBoolean());
        Assert.Equal(["canAuthor", "isAuthenticated"], authenticatedBody.EnumerateObject().Select(p => p.Name).Order());
        Assert.DoesNotContain(Alice, authenticatedBody.GetRawText());
    }

    [Theory]
    [InlineData("new")]
    [InlineData("Drafts")]
    public async Task ReservedSlugs_AreRejectedOnCreateAndSlugChange(string reserved)
    {
        var alice = factory.CreateClientAs(Alice);
        var slug = NewSlug("reserved");
        await CreateAsync(Alice, slug);

        var create = await alice.PostAsJsonAsync("/api/posts", Body(reserved), Json);
        var createErrors = (await AssertProblemAsync(create, HttpStatusCode.BadRequest)).GetProperty("errors");
        Assert.Contains("reserved", createErrors.GetProperty("Slug")[0].GetString());

        var rename = await alice.PutAsJsonAsync($"/api/posts/{slug}", Body(reserved), Json);
        await AssertProblemAsync(rename, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ListSummaries_CarryCanEdit_PerCaller()
    {
        var slug = NewSlug("owned");
        await CreateAsync(Alice, slug, publish: true);

        var asAlice = await factory.CreateClientAs(Alice).GetFromJsonAsync<List<PostSummaryResponse>>("/api/posts", Json);
        var asBob = await factory.CreateClientAs(Bob).GetFromJsonAsync<List<PostSummaryResponse>>("/api/posts", Json);
        var anonymous = await factory.CreateClientAs(null).GetFromJsonAsync<List<PostSummaryResponse>>("/api/posts", Json);

        Assert.True(asAlice!.Single(p => p.Slug == slug).CanEdit);
        Assert.False(asBob!.Single(p => p.Slug == slug).CanEdit);
        Assert.False(anonymous!.Single(p => p.Slug == slug).CanEdit);
    }

    [Fact]
    public async Task UnknownRoute_ReturnsProblemDetails() =>
        await AssertProblemAsync(await factory.CreateClientAs(null).GetAsync("/api/nope"), HttpStatusCode.NotFound);

    private static async Task<List<string>> ReadNamesAsync(Microsoft.Data.Sqlite.SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        await db.Database.ExecuteSqlRawAsync(sql);
    }
}
