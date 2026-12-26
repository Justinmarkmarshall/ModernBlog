using Microsoft.EntityFrameworkCore;
using ModernBlog.Api.Infrastructure;
using ModernBlog.Core.Persistence;
using ModernBlog.Core.Posts;

namespace ModernBlog.IntegrationTests.Api;

public sealed class LegacyAuthorTests
{
    private static readonly LegacyAuthor.Verification Pair =
        new("https://issuer.example/realm", "Subject", Guid.NewGuid().ToString(), true);

    private static async Task<BlogDbContext> OpenAsync(string? id = null)
    {
        var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE AspNetUsers (Id TEXT PRIMARY KEY)");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO AspNetUsers VALUES ({id ?? Pair.LegacyAuthorId})");
        return db;
    }

    [Theory]
    [InlineData("470e0cea-2bad-4f3d-b718-bf86b8a489d8")]
    [InlineData("20249BD7-96C9-4960-B70B-60FE0380FBF4")]
    public async Task ExplicitLinkIsIdempotentAndProtectsBothSides(string id)
    {
        var pair = Pair with { LegacyAuthorId = id };
        await using var db = await OpenAsync(id);
        var other = Guid.NewGuid().ToString();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO AspNetUsers VALUES ({other})");
        for (var i = 0; i < 10; i++)
            db.Posts.Add(new Post("Post", $"post-{i}", "Body", id));
        db.Posts.Add(new Post("Other", "other", "Body", other));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var owners = await db.Posts.ToDictionaryAsync(p => p.Id, p => p.AuthorId);

        Assert.Equal("Dry run passed. Would link one identity, preserving 10 posts.",
            await LegacyAuthor.LinkAsync(db, pair, false));
        Assert.False(await db.ApplicationUsers.AnyAsync());
        Assert.False(await db.ExternalIdentities.AnyAsync());
        Assert.StartsWith("Linked", await LegacyAuthor.LinkAsync(db, pair, true));
        Assert.StartsWith("Already linked", await LegacyAuthor.LinkAsync(db, pair, true));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LegacyAuthor.LinkAsync(db, pair with { Subject = "subject" }, true));
        db.ChangeTracker.Clear();
        var link = await db.ExternalIdentities.SingleAsync();
        Assert.Equal(id, link.ApplicationUserId);
        Assert.Equal(pair.Subject, link.Subject);
        Assert.Equal(pair.Issuer, link.Issuer);
        Assert.Equal(id, (await db.ApplicationUsers.SingleAsync()).Id);
        Assert.Equal(owners, await db.Posts.ToDictionaryAsync(p => p.Id, p => p.AuthorId));
    }

    [Fact]
    public async Task RequiresExactlyOneExactMatch()
    {
        var pair = Pair with { LegacyAuthorId = "abcd1234-1234-4567-89ab-0123456789ab" };
        await using var db = await OpenAsync(pair.LegacyAuthorId);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LegacyAuthor.LinkAsync(db, pair with { LegacyAuthorId = pair.LegacyAuthorId.ToUpperInvariant() }, true));
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE AspNetUsers RENAME TO original;
            CREATE TABLE AspNetUsers AS SELECT * FROM original UNION ALL SELECT * FROM original;
            """);
        await Assert.ThrowsAsync<InvalidDataException>(() => LegacyAuthor.LinkAsync(db, pair, true));
        Assert.False(await db.ApplicationUsers.AnyAsync());
        Assert.False(await db.ExternalIdentities.AnyAsync());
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
        Assert.Equal("different", (await db.ExternalIdentities.SingleAsync()).ApplicationUserId);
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
