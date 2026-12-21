namespace ModernBlog.Api.Posts;

/// <summary>The post does not exist, or exists but is not visible to the caller.</summary>
public sealed class PostNotFoundException(string slug)
    : Exception($"No post was found with slug '{slug}'.")
{
    public string Slug { get; } = slug;
}

/// <summary>Another post already uses the requested slug.</summary>
public sealed class SlugConflictException(string slug)
    : Exception($"A post with slug '{slug}' already exists.")
{
    public string Slug { get; } = slug;
}

/// <summary>The caller can see the post but is not its author.</summary>
public sealed class PostForbiddenException(string slug)
    : Exception($"You are not allowed to modify the post with slug '{slug}'.")
{
    public string Slug { get; } = slug;
}

/// <summary>The slug collides with a client-side route and cannot be used for a new post or slug change.</summary>
public sealed class ReservedSlugException(string slug)
    : Exception($"The slug '{slug}' is reserved. Choose a different slug.")
{
    public string Slug { get; } = slug;
}
