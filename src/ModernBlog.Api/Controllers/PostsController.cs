using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ModernBlog.Api.Contracts;
using ModernBlog.Api.Infrastructure;
using ModernBlog.Api.Posts;

namespace ModernBlog.Api.Controllers;

[ApiController]
[RequestSizeLimit(MaxRequestBytes)]
public sealed class PostsController(PostService posts, ICurrentUser currentUser) : ControllerBase
{
    private const int MaxRequestBytes = 1_048_576;

    // Only reached through actions marked [RequireCurrentUser], which guarantees an authenticated user.
    private string UserId => currentUser.UserId!;

    [HttpGet("api/posts")]
    [EndpointSummary("List published posts, newest first.")]
    [EndpointDescription("Public. canEdit is true only for posts the caller authored.")]
    [ProducesResponseType<IReadOnlyList<PostSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<PostSummaryResponse>> List(CancellationToken ct) =>
        await posts.ListPublishedAsync(currentUser.UserId, ct);

    [HttpGet("api/posts/{slug}")]
    [EndpointSummary("Get a post by slug, with its Markdown and sanitised HTML.")]
    [EndpointDescription("Published posts are public. A draft is returned only to its author; anyone else receives 404.")]
    [ProducesResponseType<PostResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<PostResponse> Get(string slug, CancellationToken ct) =>
        await posts.GetAsync(slug, currentUser.UserId, ct);

    [HttpGet("api/drafts")]
    [RequireCurrentUser]
    [EndpointSummary("List the current user's drafts, newest first.")]
    [ProducesResponseType<IReadOnlyList<PostSummaryResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IReadOnlyList<PostSummaryResponse>> ListDrafts(CancellationToken ct) =>
        await posts.ListDraftsAsync(UserId, ct);

    [HttpPost("api/posts")]
    [RequireCurrentUser]
    [EndpointSummary("Create a post as the current user (draft unless publish is true).")]
    [ProducesResponseType<PostResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<CreatedAtActionResult> Create(CreatePostRequest request, CancellationToken ct)
    {
        var post = await posts.CreateAsync(UserId, request, ct);
        return CreatedAtAction(nameof(Get), new { slug = post.Slug }, post);
    }

    [HttpPut("api/posts/{slug}")]
    [RequireCurrentUser]
    [EndpointSummary("Replace a post's content. The slug may change; it must stay unique.")]
    [ProducesResponseType<PostResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<PostResponse> Update(string slug, UpdatePostRequest request, CancellationToken ct) =>
        await posts.UpdateAsync(slug, UserId, request, ct);

    [HttpPost("api/posts/{slug}/publish")]
    [RequireCurrentUser]
    [EndpointSummary("Publish a post. Idempotent; keeps the original publication date.")]
    [ProducesResponseType<PostResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<PostResponse> Publish(string slug, CancellationToken ct) =>
        await posts.PublishAsync(slug, UserId, ct);

    [HttpPost("api/posts/{slug}/unpublish")]
    [RequireCurrentUser]
    [EndpointSummary("Return a post to draft and clear its publication date.")]
    [ProducesResponseType<PostResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<PostResponse> Unpublish(string slug, CancellationToken ct) =>
        await posts.UnpublishAsync(slug, UserId, ct);

    [HttpDelete("api/posts/{slug}")]
    [RequireCurrentUser]
    [EndpointSummary("Delete a post.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<NoContentResult> Delete(string slug, CancellationToken ct)
    {
        await posts.DeleteAsync(slug, UserId, ct);
        return NoContent();
    }

    [HttpPost("api/markdown/preview")]
    [RequireCurrentUser]
    [EndpointSummary("Render Markdown to sanitised HTML for the editor preview.")]
    [ProducesResponseType<PreviewMarkdownResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public PreviewMarkdownResponse Preview(PreviewMarkdownRequest request) => posts.Preview(request.Markdown);
}
