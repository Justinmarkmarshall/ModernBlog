namespace ModernBlog.Api.Infrastructure;

/// <summary>
/// Resolves the internal identity of the caller. <see cref="UserId"/> is the value stored in
/// <c>Post.AuthorId</c>. A later phase will provide an implementation backed by JWT bearer
/// authentication that maps the token's issuer/subject to this internal id.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    string? UserId { get; }
}

/// <summary>
/// Development-only stand-in: every request acts as the user configured in
/// <c>Development:UserId</c>. Registered only when the environment is Development.
/// </summary>
public sealed class DevelopmentCurrentUser(IConfiguration configuration) : ICurrentUser
{
    public string? UserId { get; } = NullIfBlank(configuration["Development:UserId"]);

    public bool IsAuthenticated => UserId is not null;

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Used outside Development: nobody is authenticated, so authoring access fails closed.</summary>
public sealed class AnonymousCurrentUser : ICurrentUser
{
    public bool IsAuthenticated => false;

    public string? UserId => null;
}
