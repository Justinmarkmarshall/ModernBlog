using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ModernBlog.Api.Contracts;
using ModernBlog.Core.Markdown;
using ModernBlog.Core.Persistence;
using ModernBlog.Core.Posts;

namespace ModernBlog.Api.Posts;

/// <summary>
/// Blog management logic previously embedded in the Blazor pages: listing, reading, drafting,
/// editing, publishing and deleting posts. Callers pass the already-resolved internal user id;
/// this class never decides who the caller is.
/// </summary>
public sealed class PostService(
    BlogDbContext db,
    IMarkdownRenderer markdown,
    ILogger<PostService> logger)
{
    public async Task<IReadOnlyList<PostSummaryResponse>> ListPublishedAsync(string? userId, CancellationToken ct)
    {
        var posts = await db.Posts
            .AsNoTracking()
            .Where(p => p.Status == PostStatus.Published)
            .Select(SummaryProjection(userId))
            .ToListAsync(ct);

        // SQLite cannot ORDER BY a DateTimeOffset column, so order in memory.
        return posts
            .OrderByDescending(p => p.PublishedAtUtc ?? p.CreatedAtUtc)
            .ThenByDescending(p => p.Id)
            .ToList();
    }

    public async Task<IReadOnlyList<PostSummaryResponse>> ListDraftsAsync(string userId, CancellationToken ct) =>
        await db.Posts
            .AsNoTracking()
            .Where(p => p.Status == PostStatus.Draft && p.AuthorId == userId)
            .OrderByDescending(p => p.Id)
            .Select(SummaryProjection(userId))
            .ToListAsync(ct);

    /// <summary>Returns a published post, or an unpublished one only to its author.</summary>
    public async Task<PostResponse> GetAsync(string slug, string? userId, CancellationToken ct)
    {
        var normalized = NormalizeSlug(slug);
        var post = await FindBySlugAsync(normalized, track: false, ct);

        var isOwner = userId is not null && post?.AuthorId == userId;
        if (post is null || (post.Status != PostStatus.Published && !isOwner))
        {
            throw new PostNotFoundException(normalized);
        }

        return ToResponse(post, isOwner);
    }

    public async Task<PostResponse> CreateAsync(string userId, CreatePostRequest request, CancellationToken ct)
    {
        var slug = NormalizeSlug(request.Slug);
        EnsureNotReserved(slug);
        await EnsureSlugAvailableAsync(slug, excludePostId: null, ct);

        var post = new Post(request.Title, request.Slug, request.Markdown, userId);
        post.Update(request.Title, request.Slug, request.Markdown, request.Excerpt, request.SeoTitle, request.SeoDescription);
        if (request.Publish)
        {
            post.Publish();
        }

        db.Posts.Add(post);
        await SaveAsync(post.Slug, excludePostId: null, ct);

        logger.LogInformation("Created post {PostId} with slug {Slug} (status {Status}) for user {UserId}",
            post.Id, post.Slug, post.Status, userId);

        return ToResponse(post, isOwner: true);
    }

    public async Task<PostResponse> UpdateAsync(string slug, string userId, UpdatePostRequest request, CancellationToken ct)
    {
        var post = await GetOwnedAsync(slug, userId, ct);

        var newSlug = NormalizeSlug(request.Slug);
        if (newSlug != NormalizeSlug(post.Slug))
        {
            // Only a *change* is checked, so a legacy post already stored under a reserved slug stays editable.
            EnsureNotReserved(newSlug);
        }

        await EnsureSlugAvailableAsync(newSlug, excludePostId: post.Id, ct);

        post.Update(request.Title, request.Slug, request.Markdown, request.Excerpt, request.SeoTitle, request.SeoDescription);
        await SaveAsync(post.Slug, excludePostId: post.Id, ct);

        logger.LogInformation("Updated post {PostId}, slug {Slug}", post.Id, post.Slug);

        return ToResponse(post, isOwner: true);
    }

    public async Task<PostResponse> PublishAsync(string slug, string userId, CancellationToken ct)
    {
        var post = await GetOwnedAsync(slug, userId, ct);

        post.Publish();
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Published post {PostId}, slug {Slug}", post.Id, post.Slug);

        return ToResponse(post, isOwner: true);
    }

    public async Task<PostResponse> UnpublishAsync(string slug, string userId, CancellationToken ct)
    {
        var post = await GetOwnedAsync(slug, userId, ct);

        post.ReturnToDraft();
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Returned post {PostId}, slug {Slug} to draft", post.Id, post.Slug);

        return ToResponse(post, isOwner: true);
    }

    public async Task DeleteAsync(string slug, string userId, CancellationToken ct)
    {
        var post = await GetOwnedAsync(slug, userId, ct);

        db.Posts.Remove(post);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Deleted post {PostId}, slug {Slug}", post.Id, post.Slug);
    }

    public PreviewMarkdownResponse Preview(string source) => new(markdown.Render(source));

    // Posts created by older Blazor code could be stored with a non-normalised slug, so compare case-insensitively.
    private Task<Post?> FindBySlugAsync(string normalizedSlug, bool track, CancellationToken ct)
    {
        var query = track ? db.Posts : db.Posts.AsNoTracking();
        return query.FirstOrDefaultAsync(p => p.Slug.ToLower() == normalizedSlug, ct);
    }

    private async Task<Post> GetOwnedAsync(string slug, string userId, CancellationToken ct)
    {
        var normalized = NormalizeSlug(slug);
        var post = await FindBySlugAsync(normalized, track: true, ct)
            ?? throw new PostNotFoundException(normalized);

        if (post.AuthorId == userId)
        {
            return post;
        }

        // Drafts of other users must not be discoverable; published posts are public, so 403 reveals nothing.
        throw post.Status == PostStatus.Published
            ? new PostForbiddenException(normalized)
            : new PostNotFoundException(normalized);
    }

    private Task<bool> IsSlugTakenAsync(string normalizedSlug, Guid? excludePostId, CancellationToken ct) =>
        db.Posts.AsNoTracking().AnyAsync(p => p.Slug.ToLower() == normalizedSlug && p.Id != excludePostId, ct);

    private void EnsureNotReserved(string normalizedSlug)
    {
        if (PostLimits.ReservedSlugs.Contains(normalizedSlug))
        {
            logger.LogInformation("Rejected reserved slug {Slug}", normalizedSlug);
            throw new ReservedSlugException(normalizedSlug);
        }
    }

    private async Task EnsureSlugAvailableAsync(string normalizedSlug, Guid? excludePostId, CancellationToken ct)
    {
        if (await IsSlugTakenAsync(normalizedSlug, excludePostId, ct))
        {
            logger.LogInformation("Slug conflict for {Slug}", normalizedSlug);
            throw new SlugConflictException(normalizedSlug);
        }
    }

    // The unique index on Slug is the source of truth; this turns a lost race into the same 409 as the pre-check.
    private async Task SaveAsync(string normalizedSlug, Guid? excludePostId, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await IsSlugTakenAsync(normalizedSlug, excludePostId, ct))
            {
                logger.LogInformation("Slug conflict for {Slug} detected on save", normalizedSlug);
                throw new SlugConflictException(normalizedSlug);
            }

            throw;
        }
    }

    private static string NormalizeSlug(string slug) => slug.Trim().ToLowerInvariant();

    // A translatable projection so list queries do not load each post's Markdown body.
    private static Expression<Func<Post, PostSummaryResponse>> SummaryProjection(string? userId) => p => new PostSummaryResponse(
        p.Id, p.Title, p.Slug, p.Excerpt, p.Status, p.CreatedAtUtc, p.UpdatedAtUtc, p.PublishedAtUtc,
        userId != null && p.AuthorId == userId);

    private PostResponse ToResponse(Post p, bool isOwner) => new(
        p.Id, p.Title, p.Slug, p.Markdown, markdown.Render(p.Markdown), p.Excerpt, p.SeoTitle, p.SeoDescription,
        p.Status, p.CreatedAtUtc, p.UpdatedAtUtc, p.PublishedAtUtc, isOwner);
}
