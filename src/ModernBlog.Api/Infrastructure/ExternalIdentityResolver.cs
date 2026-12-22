using Microsoft.EntityFrameworkCore;
using ModernBlog.Core.Identity;
using ModernBlog.Core.Persistence;

namespace ModernBlog.Api.Infrastructure;

internal sealed record ExternalKey(string Issuer, string Subject);
internal sealed record ResolvedIdentity(string UserId, bool Created);

internal interface IExternalIdentityResolver
{
    Task<ResolvedIdentity> ResolveAsync(ExternalKey key, CancellationToken ct);
}

internal sealed class ExternalIdentityResolver(IServiceScopeFactory scopes, TimeProvider clock)
    : IExternalIdentityResolver
{
    public async Task<ResolvedIdentity> ResolveAsync(ExternalKey key, CancellationToken ct)
    {
        // Isolate failed writes and tracking from the post service, especially in ReportOnly.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        // SQLite begins an immediate write transaction before the lookup. Concurrent first
        // sign-ins wait here and then see the winner. The unique index is the final guard.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var identity = await db.ExternalIdentities.Include(x => x.User)
            .SingleOrDefaultAsync(x => x.Issuer == key.Issuer && x.Subject == key.Subject, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var created = identity is null;
        if (identity is null)
        {
            identity = new ExternalIdentity
            {
                Issuer = key.Issuer,
                Subject = key.Subject,
                CreatedAtUtc = now,
                LastSeenAtUtc = now,
                User = new ApplicationIdentity { CreatedAtUtc = now, LastSeenAtUtc = now }
            };
            db.ExternalIdentities.Add(identity);
        }
        else
        {
            identity.LastSeenAtUtc = now;
            identity.User.LastSeenAtUtc = now;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new ResolvedIdentity(identity.User.Id, created);
    }
}
