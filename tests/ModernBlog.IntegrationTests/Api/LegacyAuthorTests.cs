using Microsoft.EntityFrameworkCore;
using ModernBlog.Api.Infrastructure;
using ModernBlog.Core.Persistence;

namespace ModernBlog.IntegrationTests.Api;

public sealed class LegacyAuthorTests
{
    private static readonly LegacyAuthor.Verification Pair =
        new("https://issuer.example/realm", "Subject", LegacyAuthor.AuthorId, true);

    private static async Task<BlogDbContext> OpenAsync()
    {
        var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE AspNetUsers (Id TEXT PRIMARY KEY)");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO AspNetUsers VALUES ({LegacyAuthor.AuthorId})");
        return db;
    }

    [Fact]
    public async Task ExplicitLinkIsIdempotentAndProtectsBothSides()
    {
        await using var db = await OpenAsync();
        Assert.StartsWith("Dry run", await LegacyAuthor.LinkAsync(db, Pair, false));
        Assert.Empty(await db.ApplicationUsers.ToListAsync());
        Assert.StartsWith("Linked", await LegacyAuthor.LinkAsync(db, Pair, true));
        Assert.StartsWith("Already linked", await LegacyAuthor.LinkAsync(db, Pair, true));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LegacyAuthor.LinkAsync(db, Pair with { Subject = "subject" }, true));
        var link = await db.ExternalIdentities.SingleAsync();
        Assert.Equal(LegacyAuthor.AuthorId, link.ApplicationUserId);
        Assert.Equal(Pair.Subject, link.Subject);
        Assert.Single(await db.ApplicationUsers.ToListAsync());
    }

    [Fact]
    public async Task RejectsUnverifiedInputOrMissingLegacyAccount()
    {
        await using var db = await OpenAsync();
        foreach (var invalid in new[] { Pair with { Verified = false }, Pair with { Subject = " " },
            Pair with { LegacyAuthorId = "other" }, Pair with { Issuer = "http://issuer.example" } })
            await Assert.ThrowsAsync<InvalidDataException>(() => LegacyAuthor.LinkAsync(db, invalid, true));
        await db.Database.ExecuteSqlRawAsync("DELETE FROM AspNetUsers");
        await Assert.ThrowsAsync<InvalidDataException>(() => LegacyAuthor.LinkAsync(db, Pair, true));
        Assert.Empty(await db.ApplicationUsers.ToListAsync());
    }

    [Fact]
    public async Task RefusesToMoveAnExistingExternalLogin()
    {
        await using var db = await OpenAsync();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO application_users VALUES ('different', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);
            INSERT INTO external_identities (Id, ApplicationUserId, Issuer, Subject, CreatedAtUtc, LastSeenAtUtc)
            VALUES ('00000000-0000-0000-0000-000000000001', 'different', 'https://issuer.example/realm',
                    'Subject', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);
            """);
        await Assert.ThrowsAsync<InvalidDataException>(() => LegacyAuthor.LinkAsync(db, Pair, true));
        Assert.Equal("different", (await db.ApplicationUsers.SingleAsync()).Id);
    }

    [Fact]
    public async Task MappingFailureRollsBackUserCreation()
    {
        await using var db = await OpenAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_mapping BEFORE INSERT ON external_identities
            BEGIN SELECT RAISE(ABORT, 'test failure'); END;
            """);
        await Assert.ThrowsAsync<DbUpdateException>(() => LegacyAuthor.LinkAsync(db, Pair, true));
        Assert.False(await db.ApplicationUsers.AnyAsync());
        Assert.False(await db.ExternalIdentities.AnyAsync());
    }
}
