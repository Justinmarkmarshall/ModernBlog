using ModernBlog.Core.Posts;

namespace ModernBlog.UnitTests;

public class PostTests
{
    private static Post NewPost() => new("  Title  ", "  My-Slug ", "body", "author-1");

    [Fact]
    public void Constructor_NormalisesAndStartsAsDraft()
    {
        var post = NewPost();

        Assert.Equal("Title", post.Title);
        Assert.Equal("my-slug", post.Slug);
        Assert.Equal(PostStatus.Draft, post.Status);
        Assert.Null(post.PublishedAtUtc);
        Assert.Equal("author-1", post.AuthorId);
        Assert.NotEqual(Guid.Empty, post.Id);
    }

    [Theory]
    [InlineData("", "slug", "body")]
    [InlineData("title", " ", "body")]
    [InlineData("title", "slug", "  ")]
    public void Constructor_RejectsBlankRequiredFields(string title, string slug, string markdown) =>
        Assert.ThrowsAny<ArgumentException>(() => new Post(title, slug, markdown, "author"));

    [Fact]
    public void Publish_KeepsFirstPublicationDate()
    {
        var post = NewPost();

        post.Publish();
        var first = post.PublishedAtUtc;
        post.Publish();

        Assert.Equal(PostStatus.Published, post.Status);
        Assert.NotNull(first);
        Assert.Equal(first, post.PublishedAtUtc);
    }

    [Fact]
    public void ReturnToDraft_ClearsPublicationDate()
    {
        var post = NewPost();
        post.Publish();

        post.ReturnToDraft();

        Assert.Equal(PostStatus.Draft, post.Status);
        Assert.Null(post.PublishedAtUtc);
    }

    [Fact]
    public void Update_TrimsOptionalFieldsAndNormalisesSlug()
    {
        var post = NewPost();

        post.Update("New", "New-Slug", "new body", "  excerpt ", " seo ", " desc ");

        Assert.Equal("new-slug", post.Slug);
        Assert.Equal("excerpt", post.Excerpt);
        Assert.Equal("seo", post.SeoTitle);
        Assert.Equal("desc", post.SeoDescription);
    }
}
