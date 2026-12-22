namespace ModernBlog.Core.Identity;

public sealed class ApplicationIdentity
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required DateTime CreatedAtUtc { get; init; }
    public required DateTime LastSeenAtUtc { get; set; }
}

public sealed class ExternalIdentity
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Issuer { get; init; }
    public required string Subject { get; init; }
    public string ApplicationUserId { get; private set; } = null!;
    public required ApplicationIdentity User { get; init; }
    public required DateTime CreatedAtUtc { get; init; }
    public required DateTime LastSeenAtUtc { get; set; }
}
