using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using ModernBlog.Api.Contracts;
using ModernBlog.Api.Posts;
using ModernBlog.Core.Markdown;
using ModernBlog.Core.Persistence;
using ModernBlog.Core.Posts;

namespace ModernBlog.UnitTests;

public sealed class PostServiceTests : IAsyncLifetime
{
    private const string Alice = "alice";
    private const string Bob = "bob";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DbContextOptions<BlogDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _options = BuildOptions();
        await using var db = new BlogDbContext(_options);
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    private DbContextOptions<BlogDbContext> BuildOptions(params IInterceptor[] interceptors) =>
        new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite(_connection, b => b.MigrationsAssembly("ModernBlog.Core"))
            .AddInterceptors(interceptors)
            .Options;

    // A fresh context per call mirrors the per-request scope used in the API.
    private PostService Service(DbContextOptions<BlogDbContext>? options = null) =>
        new(new BlogDbContext(options ?? _options), new MarkdownRenderer(), NullLogger<PostService>.Instance);

    private static CreatePostRequest NewRequest(string slug, bool publish = false, string title = "Title") => new()
    {
        Title = title,
        Slug = slug,
        Markdown = "# Hello",
        Publish = publish
    };

    private static UpdatePostRequest UpdateRequest(string slug, string title = "Changed") => new()
    {
        Title = title,
        Slug = slug,
        Markdown = "changed"
    };

    private async Task SeedAsync(string sql, params object[] parameters)
    {
        await using var db = new BlogDbContext(_options);
        await db.Database.ExecuteSqlRawAsync(sql, parameters);
    }

    [Fact]
    public async Task Create_SavesDraftOwnedByCaller()
    {
        var created = await Service().CreateAsync(Alice, NewRequest("My-Post"), default);

        Assert.Equal("my-post", created.Slug);
        Assert.Equal(PostStatus.Draft, created.Status);
        Assert.Null(created.PublishedAtUtc);
        Assert.True(created.CanEdit);
        Assert.Contains("<h1", created.Html);

        await using var db = new BlogDbContext(_options);
        Assert.Equal(Alice, (await db.Posts.SingleAsync()).AuthorId);
    }

    [Fact]
    public async Task Create_WithPublish_PublishesImmediately()
    {
        var created = await Service().CreateAsync(Alice, NewRequest("pub", publish: true), default);

        Assert.Equal(PostStatus.Published, created.Status);
        Assert.NotNull(created.PublishedAtUtc);
    }

    [Theory]
    [InlineData("same-slug")]
    [InlineData("SAME-SLUG")]
    public async Task Create_DuplicateSlug_ThrowsConflictRegardlessOfCase(string duplicate)
    {
        await Service().CreateAsync(Alice, NewRequest("same-slug"), default);

        var ex = await Assert.ThrowsAsync<SlugConflictException>(
            () => Service().CreateAsync(Bob, NewRequest(duplicate), default));

        Assert.Equal("same-slug", ex.Slug);
    }

    [Fact]
    public async Task Create_WhenSlugIsTakenBetweenCheckAndSave_StillThrowsConflict()
    {
        // Inject a conflicting row after the service's pre-check but before its INSERT.
        var options = BuildOptions(new InsertConflictingPostInterceptor("raced"));

        await Assert.ThrowsAsync<SlugConflictException>(
            () => Service(options).CreateAsync(Alice, NewRequest("raced"), default));

        await using var db = new BlogDbContext(_options);
        Assert.Single(await db.Posts.ToListAsync());
    }

    [Fact]
    public async Task Get_DraftIsVisibleOnlyToItsAuthor()
    {
        await Service().CreateAsync(Alice, NewRequest("draft"), default);

        Assert.Equal("draft", (await Service().GetAsync("draft", Alice, default)).Slug);
        await Assert.ThrowsAsync<PostNotFoundException>(() => Service().GetAsync("draft", Bob, default));
        await Assert.ThrowsAsync<PostNotFoundException>(() => Service().GetAsync("draft", null, default));
    }

    [Fact]
    public async Task Get_PublishedPostIsPublic_AndCanEditIsOnlyForAuthor()
    {
        await Service().CreateAsync(Alice, NewRequest("live", publish: true), default);

        Assert.False((await Service().GetAsync("live", null, default)).CanEdit);
        Assert.False((await Service().GetAsync("live", Bob, default)).CanEdit);
        Assert.True((await Service().GetAsync("live", Alice, default)).CanEdit);
    }

    [Fact]
    public async Task Get_UnknownSlug_ThrowsNotFound() =>
        await Assert.ThrowsAsync<PostNotFoundException>(() => Service().GetAsync("nope", Alice, default));

    [Fact]
    public async Task Get_FindsLegacyRowsWithNonNormalisedSlugs()
    {
        // The old Blazor edit page wrote slugs verbatim, so existing data may contain upper case.
        await SeedAsync("""
            INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc, PublishedAtUtc)
            VALUES ('11111111-1111-1111-1111-111111111111', 'Legacy', 'Legacy-Slug', 'text', 'old-author', 1,
                    '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00')
            """);

        var post = await Service().GetAsync("LEGACY-slug", null, default);

        Assert.Equal("Legacy-Slug", post.Slug);
    }

    [Fact]
    public async Task ListPublished_ReturnsOnlyPublished_NewestFirst_WithoutMarkdownBody()
    {
        await SeedAsync("""
            INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc, PublishedAtUtc) VALUES
            ('00000000-0000-0000-0000-000000000001', 'Old', 'old', 'x', 'a', 1, '2026-01-01 00:00:00+00:00', '2026-01-01 00:00:00+00:00', '2026-01-02 00:00:00+00:00'),
            ('00000000-0000-0000-0000-000000000002', 'New', 'new', 'x', 'a', 1, '2026-01-01 00:00:00+00:00', '2026-01-01 00:00:00+00:00', '2026-03-01 00:00:00+00:00'),
            ('00000000-0000-0000-0000-000000000003', 'Mid', 'mid', 'x', 'a', 1, '2026-02-01 00:00:00+00:00', '2026-02-01 00:00:00+00:00', NULL),
            ('00000000-0000-0000-0000-000000000004', 'Draft', 'draft', 'x', 'a', 0, '2026-04-01 00:00:00+00:00', '2026-04-01 00:00:00+00:00', NULL)
            """);

        var list = await Service().ListPublishedAsync(null, default);

        Assert.Equal(["new", "mid", "old"], list.Select(p => p.Slug));
    }

    [Fact]
    public async Task ListPublished_CanEditIsTrueOnlyForTheCallersOwnPosts()
    {
        await Service().CreateAsync(Alice, NewRequest("alice-live", publish: true), default);
        await Service().CreateAsync(Bob, NewRequest("bob-live", publish: true), default);

        var asAlice = (await Service().ListPublishedAsync(Alice, default)).ToDictionary(p => p.Slug, p => p.CanEdit);
        var anonymous = await Service().ListPublishedAsync(null, default);

        Assert.True(asAlice["alice-live"]);
        Assert.False(asAlice["bob-live"]);
        Assert.All(anonymous, p => Assert.False(p.CanEdit));
    }

    [Fact]
    public async Task ListDrafts_AreAlwaysEditableByTheirAuthor()
    {
        await Service().CreateAsync(Alice, NewRequest("mine"), default);

        Assert.All(await Service().ListDraftsAsync(Alice, default), p => Assert.True(p.CanEdit));
    }

    [Theory]
    [InlineData("new")]
    [InlineData("NEW")]
    [InlineData("drafts")]
    public async Task Create_ReservedSlug_IsRejected(string slug)
    {
        var ex = await Assert.ThrowsAsync<ReservedSlugException>(
            () => Service().CreateAsync(Alice, NewRequest(slug), default));

        Assert.Equal(slug.ToLowerInvariant(), ex.Slug);
        await using var db = new BlogDbContext(_options);
        Assert.Empty(await db.Posts.ToListAsync());
    }

    [Fact]
    public async Task Update_ChangingSlugToAReservedOne_IsRejected()
    {
        await Service().CreateAsync(Alice, NewRequest("fine"), default);

        await Assert.ThrowsAsync<ReservedSlugException>(
            () => Service().UpdateAsync("fine", Alice, UpdateRequest("drafts"), default));

        Assert.Equal("fine", (await Service().GetAsync("fine", Alice, default)).Slug);
    }

    [Fact]
    public async Task ExistingPostsStoredUnderAReservedSlug_AreNotTouched_ButRemainReadableAndEditable()
    {
        await SeedAsync("""
            INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc, PublishedAtUtc)
            VALUES ('33333333-3333-3333-3333-333333333333', 'Legacy', 'new', 'text', 'alice', 1,
                    '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00')
            """);

        Assert.Equal("new", (await Service().GetAsync("new", null, default)).Slug);

        var updated = await Service().UpdateAsync("new", Alice, UpdateRequest("new", "Edited"), default);

        Assert.Equal("Edited", updated.Title);
        Assert.Equal("new", updated.Slug);
        await Assert.ThrowsAsync<ReservedSlugException>(
            () => Service().UpdateAsync("new", Alice, UpdateRequest("drafts"), default));
    }

    [Fact]
    public async Task ListDrafts_ReturnsOnlyCallersDrafts()
    {
        await Service().CreateAsync(Alice, NewRequest("alice-draft"), default);
        await Service().CreateAsync(Alice, NewRequest("alice-live", publish: true), default);
        await Service().CreateAsync(Bob, NewRequest("bob-draft"), default);

        var drafts = await Service().ListDraftsAsync(Alice, default);

        Assert.Equal(["alice-draft"], drafts.Select(p => p.Slug));
    }

    [Fact]
    public async Task Update_ChangesContentAndSlug_AndKeepsStatus()
    {
        await Service().CreateAsync(Alice, NewRequest("before", publish: true), default);

        var updated = await Service().UpdateAsync("before", Alice, UpdateRequest("After", "New title"), default);

        Assert.Equal("after", updated.Slug);
        Assert.Equal("New title", updated.Title);
        Assert.Equal(PostStatus.Published, updated.Status);
        await Assert.ThrowsAsync<PostNotFoundException>(() => Service().GetAsync("before", Alice, default));
    }

    [Fact]
    public async Task Update_KeepingOwnSlug_IsNotAConflict()
    {
        await Service().CreateAsync(Alice, NewRequest("mine"), default);

        var updated = await Service().UpdateAsync("mine", Alice, UpdateRequest("MINE"), default);

        Assert.Equal("mine", updated.Slug);
    }

    [Fact]
    public async Task Update_ToAnotherPostsSlug_ThrowsConflict_AndChangesNothing()
    {
        await Service().CreateAsync(Alice, NewRequest("first"), default);
        await Service().CreateAsync(Alice, NewRequest("second"), default);

        await Assert.ThrowsAsync<SlugConflictException>(
            () => Service().UpdateAsync("second", Alice, UpdateRequest("first"), default));

        Assert.Equal("Title", (await Service().GetAsync("second", Alice, default)).Title);
    }

    [Fact]
    public async Task Mutations_OnAnotherUsersPublishedPost_AreForbidden()
    {
        await Service().CreateAsync(Alice, NewRequest("alices", publish: true), default);

        await Assert.ThrowsAsync<PostForbiddenException>(() => Service().UpdateAsync("alices", Bob, UpdateRequest("alices"), default));
        await Assert.ThrowsAsync<PostForbiddenException>(() => Service().PublishAsync("alices", Bob, default));
        await Assert.ThrowsAsync<PostForbiddenException>(() => Service().UnpublishAsync("alices", Bob, default));
        await Assert.ThrowsAsync<PostForbiddenException>(() => Service().DeleteAsync("alices", Bob, default));
    }

    [Fact]
    public async Task Mutations_OnAnotherUsersDraft_ReportNotFound_SoDraftsStayHidden()
    {
        await Service().CreateAsync(Alice, NewRequest("secret"), default);

        await Assert.ThrowsAsync<PostNotFoundException>(() => Service().UpdateAsync("secret", Bob, UpdateRequest("secret"), default));
        await Assert.ThrowsAsync<PostNotFoundException>(() => Service().PublishAsync("secret", Bob, default));
        await Assert.ThrowsAsync<PostNotFoundException>(() => Service().DeleteAsync("secret", Bob, default));
    }

    [Fact]
    public async Task Publish_IsIdempotent_AndKeepsOriginalDate()
    {
        await Service().CreateAsync(Alice, NewRequest("p"), default);

        var first = await Service().PublishAsync("p", Alice, default);
        var second = await Service().PublishAsync("p", Alice, default);

        Assert.Equal(PostStatus.Published, second.Status);
        Assert.Equal(first.PublishedAtUtc, second.PublishedAtUtc);
    }

    [Fact]
    public async Task Unpublish_ReturnsToDraft_AndClearsDate()
    {
        await Service().CreateAsync(Alice, NewRequest("u", publish: true), default);

        var result = await Service().UnpublishAsync("u", Alice, default);

        Assert.Equal(PostStatus.Draft, result.Status);
        Assert.Null(result.PublishedAtUtc);
        Assert.Empty(await Service().ListPublishedAsync(null, default));
    }

    [Fact]
    public async Task Delete_RemovesPost()
    {
        await Service().CreateAsync(Alice, NewRequest("gone"), default);

        await Service().DeleteAsync("gone", Alice, default);

        await using var db = new BlogDbContext(_options);
        Assert.Empty(await db.Posts.ToListAsync());
    }

    [Fact]
    public void Preview_ReturnsSanitisedHtml()
    {
        var result = Service().Preview("**ok** <script>alert(1)</script>");

        Assert.Contains("<strong>ok</strong>", result.Html);
        Assert.DoesNotContain("<script", result.Html);
    }

    [Fact]
    public async Task ModelMatchesTheExistingSchema_SoNoNewMigrationIsNeeded()
    {
        await using var db = new BlogDbContext(_options);

        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    // Simulates another writer claiming the slug between the pre-check and SaveChanges.
    private sealed class InsertConflictingPostInterceptor(string slug) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await eventData.Context!.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc)
                    VALUES ('22222222-2222-2222-2222-222222222222', 'Racer', {0}, 'x', 'other', 0,
                            '2026-01-01 00:00:00+00:00', '2026-01-01 00:00:00+00:00')
                    """,
                    [slug], cancellationToken);
            }

            return result;
        }
    }
}
