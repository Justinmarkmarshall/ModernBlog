namespace ModernBlog.Api.Infrastructure;

/// <summary>
/// Resolves the internal identity of the caller. <see cref="UserId"/> is the value stored in
/// <c>Post.AuthorId</c>. Bearer authentication alone supplies no internal user ID.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    string? UserId { get; }
}

/// <summary>
/// Development-only stand-in: every request acts as the user configured in
/// <c>Development:UserId</c>. Registered only in Development with an explicit opt-in.
/// </summary>
public sealed class DevelopmentCurrentUser(IConfiguration configuration) : ICurrentUser
{
    public string? UserId { get; } = NullIfBlank(configuration["Development:UserId"]);

    public bool IsAuthenticated => UserId is not null;

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Used when no internal identity is available.</summary>
public sealed class AnonymousCurrentUser : ICurrentUser
{
    public bool IsAuthenticated => false;

    public string? UserId => null;
}
