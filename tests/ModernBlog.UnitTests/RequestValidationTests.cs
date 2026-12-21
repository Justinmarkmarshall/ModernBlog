using System.ComponentModel.DataAnnotations;
using ModernBlog.Api.Contracts;

namespace ModernBlog.UnitTests;

public class RequestValidationTests
{
    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    private static CreatePostRequest Valid() => new()
    {
        Title = "Title",
        Slug = "a-valid-slug",
        Markdown = "body"
    };

    [Fact]
    public void ValidRequest_PassesValidation() => Assert.Empty(Validate(Valid()));

    [Theory]
    [InlineData("has space")]
    [InlineData("under_score")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("double--hyphen")]
    [InlineData("slash/inside")]
    [InlineData("dots.in.it")]
    [InlineData("")]
    public void InvalidSlug_IsRejected(string slug)
    {
        var request = new CreatePostRequest { Title = "t", Slug = slug, Markdown = "b" };

        Assert.Contains(Validate(request), r => r.MemberNames.Contains(nameof(CreatePostRequest.Slug)));
    }

    [Theory]
    [InlineData("Mixed-Case-123")]
    [InlineData("a")]
    [InlineData("2026")]
    public void ValidSlug_IsAccepted(string slug) =>
        Assert.Empty(Validate(new CreatePostRequest { Title = "t", Slug = slug, Markdown = "b" }));

    [Fact]
    public void WhitespaceOnlyRequiredFields_AreRejected()
    {
        var request = new CreatePostRequest { Title = "   ", Slug = "slug", Markdown = "  " };

        var members = Validate(request).SelectMany(r => r.MemberNames).ToList();

        Assert.Contains(nameof(CreatePostRequest.Title), members);
        Assert.Contains(nameof(CreatePostRequest.Markdown), members);
    }

    [Fact]
    public void LengthLimits_MirrorTheDatabaseSchema()
    {
        var request = new CreatePostRequest
        {
            Title = new string('a', PostLimits.TitleMaxLength + 1),
            Slug = new string('a', PostLimits.SlugMaxLength + 1),
            Markdown = "b",
            SeoTitle = new string('a', PostLimits.SeoTitleMaxLength + 1),
            SeoDescription = new string('a', PostLimits.SeoDescriptionMaxLength + 1)
        };

        var members = Validate(request).SelectMany(r => r.MemberNames).ToList();

        Assert.Contains(nameof(CreatePostRequest.Title), members);
        Assert.Contains(nameof(CreatePostRequest.Slug), members);
        Assert.Contains(nameof(CreatePostRequest.SeoTitle), members);
        Assert.Contains(nameof(CreatePostRequest.SeoDescription), members);
    }
}
