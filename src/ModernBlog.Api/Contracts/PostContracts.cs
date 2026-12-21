using System.ComponentModel.DataAnnotations;
using ModernBlog.Core.Posts;

namespace ModernBlog.Api.Contracts;

// Limits mirror the column sizes configured in BlogDbContext.
public static class PostLimits
{
    public const int TitleMaxLength = 200;
    public const int SlugMaxLength = 220;
    public const int SeoTitleMaxLength = 70;
    public const int SeoDescriptionMaxLength = 160;

    // Lowercase/uppercase letters and digits separated by single hyphens; keeps slugs safe in URLs.
    public const string SlugPattern = "^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$";
}

public class UpdatePostRequest
{
    [Required, StringLength(PostLimits.TitleMaxLength)]
    public string Title { get; init; } = string.Empty;

    /// <summary>URL slug. Letters, digits and single hyphens only; stored lowercase and unique.</summary>
    [Required, StringLength(PostLimits.SlugMaxLength)]
    [RegularExpression(PostLimits.SlugPattern, ErrorMessage = "Slug may contain only letters, digits and single hyphens.")]
    public string Slug { get; init; } = string.Empty;

    [Required]
    public string Markdown { get; init; } = string.Empty;

    public string? Excerpt { get; init; }

    [StringLength(PostLimits.SeoTitleMaxLength)]
    public string? SeoTitle { get; init; }

    [StringLength(PostLimits.SeoDescriptionMaxLength)]
    public string? SeoDescription { get; init; }
}

public sealed class CreatePostRequest : UpdatePostRequest
{
    /// <summary>Publish immediately instead of saving as a draft.</summary>
    public bool Publish { get; init; }
}

public sealed class PreviewMarkdownRequest
{
    [Required]
    public string Markdown { get; init; } = string.Empty;
}

public sealed record PostSummaryResponse(
    Guid Id,
    string Title,
    string Slug,
    string? Excerpt,
    PostStatus Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record PostResponse(
    Guid Id,
    string Title,
    string Slug,
    string Markdown,
    string Html,
    string? Excerpt,
    string? SeoTitle,
    string? SeoDescription,
    PostStatus Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc,
    bool CanEdit);

public sealed record PreviewMarkdownResponse(string Html);
