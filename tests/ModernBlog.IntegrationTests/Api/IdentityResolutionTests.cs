using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModernBlog.Api.Infrastructure;
using ModernBlog.Core.Persistence;

namespace ModernBlog.IntegrationTests.Api;

public sealed partial class BearerTests
{
    [Fact]
    public async Task ModeSwitchPreservesDevelopmentDraftOwnershipAndIsolatesExternalAuthors()
    {
        await using var factory = ApiFactory.Create("Development", true, "dev-user", true);
        var probe = new Probe();
        var token = Token("complete");
        await using (var report = factory.WithWebHostBuilder(b => Setup(b, probe, "ReportOnly")))
        {
            using var client = report.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var created = await client.PostAsJsonAsync("/api/posts",
                new { title = "Local draft", slug = "dev-only", markdown = "Draft" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.Equal("dev-user", probe.Author);
            Assert.Contains("dev-only", await client.GetStringAsync("/api/drafts"));
        }

        await using var enforced = factory.WithWebHostBuilder(b => Setup(b, new Probe()));
        using var author = enforced.CreateClient();
        author.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.DoesNotContain("dev-only", await author.GetStringAsync("/api/drafts"));
        using var own = await author.PostAsJsonAsync("/api/posts",
            new { title = "External draft", slug = "external-only", markdown = "Draft" });
        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        Assert.Contains("external-only", await author.GetStringAsync("/api/drafts"));
        author.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Token("complete", subject: "another"));
        Assert.DoesNotContain("external-only", await author.GetStringAsync("/api/drafts"));
        Assert.Equal(HttpStatusCode.NotFound, (await author.GetAsync("/api/posts/external-only")).StatusCode);
    }

    [Fact]
    public async Task UpgradePreservesExistingDraftAndAuthor()
    {
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.MigrateAsync("20260801113048_CreateBlogSchema");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO posts (Id, Title, Slug, Markdown, AuthorId, Status, CreatedAtUtc, UpdatedAtUtc)
            VALUES ({Guid.NewGuid().ToString().ToUpperInvariant()}, 'Draft', 'existing', 'secret', 'dev-user', 0,
                '2026-01-01 10:00:00+00:00', '2026-01-01 10:00:00+00:00')
            """);
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        var post = await db.Posts.SingleAsync();
        Assert.Equal("dev-user", post.AuthorId);
        Assert.Equal("secret", post.Markdown);
        Assert.False(await db.ApplicationUsers.AnyAsync());
        Assert.False(await db.ExternalIdentities.AnyAsync());
    }

    [Fact]
    public async Task ReportOnlyPersistsWithoutPublishingAndEnforcedReusesAfterRestart()
    {
        await using var factory = ApiFactory.Create("Development", true, "dev", false);
        var first = new Probe();
        var token = Token("valid");
        DateTime created;
        await using (var report = factory.WithWebHostBuilder(b => Setup(b, first, "ReportOnly")))
        {
            using var client = report.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, await Drafts(client, token));
            Assert.False(first.Published);
            Assert.Null(first.Author);
            Assert.NotNull(first.Resolved);
            using var scope = report.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            var link = await db.ExternalIdentities.Include(x => x.User).SingleAsync();
            Assert.Equal(Issuer, link.Issuer);
            Assert.Equal("person", link.Subject);
            Assert.Equal(first.Resolved, link.ApplicationUserId);
            created = link.CreatedAtUtc;
            Assert.Equal(created, link.LastSeenAtUtc);
            Assert.Equal(created, link.User.CreatedAtUtc);
        }

        var second = new Probe();
        await using var enforced = factory.WithWebHostBuilder(b => Setup(b, second));
        using var next = enforced.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Drafts(next, token));
        Assert.True(second.Published);
        Assert.Equal(first.Resolved, second.Author);
        Assert.Equal(first.Profile, second.Profile);
        using var check = enforced.Services.CreateScope();
        var database = check.ServiceProvider.GetRequiredService<BlogDbContext>();
        var identity = await database.ExternalIdentities.Include(x => x.User).SingleAsync();
        Assert.Equal(created, identity.CreatedAtUtc);
        Assert.True(identity.LastSeenAtUtc > created);
        Assert.Equal(identity.LastSeenAtUtc, identity.User.LastSeenAtUtc);
        Assert.Equal(1, await database.ApplicationUsers.CountAsync());
    }

    [Fact]
    public async Task ConcurrentFirstRequestsCreateOneMappingWithoutOrphans()
    {
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b => Configure(b, "Enforced", new Discovery()));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token("complete"));
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.GetAsync("/api/drafts")));
        foreach (var response in responses)
        {
            using (response) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        Assert.Equal(1, await db.ApplicationUsers.CountAsync());
        Assert.Equal(1, await db.ExternalIdentities.CountAsync());
    }

    [Theory]
    [InlineData("ReportOnly", 200)]
    [InlineData("Disabled", 200)]
    [InlineData("Enforced", 401)]
    public async Task RejectedOrDisabledTokensCannotProvisionOrEnrich(string mode, int expected)
    {
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Development", true, "dev", true);
        await using var app = factory.WithWebHostBuilder(b => Setup(b, probe, mode));
        using var client = app.CreateClient();
        foreach (var scenario in new[] { "expired", "forged", "noScope", "missingSubject", "issuer", "audience" })
        {
            Assert.Equal(expected, (int)await Drafts(client, Token(scenario)));
            Assert.False(probe.Published);
            Assert.Null(probe.Resolved);
        }
        if (mode == "Disabled") Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
        Assert.Equal(0, probe.Calls);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        Assert.False(await db.ApplicationUsers.AnyAsync());
        Assert.False(await db.ExternalIdentities.AnyAsync());
    }

    private sealed class BrokenResolver : IExternalIdentityResolver
    {
        public Task<ResolvedIdentity> ResolveAsync(ExternalKey key, CancellationToken ct) =>
            throw new DbUpdateException();
    }

    [Theory]
    [InlineData("ReportOnly", true, 200)]
    [InlineData("ReportOnly", false, 401)]
    [InlineData("Enforced", true, 503)]
    public async Task ResolutionFailureCannotChangeReportOnlyOrGrantAccess(string mode, bool dev, int expected)
    {
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Development", true, "dev", dev);
        await using var app = factory.WithWebHostBuilder(b =>
        {
            Setup(b, probe, mode);
            b.ConfigureServices(s => s.AddSingleton<IExternalIdentityResolver>(new BrokenResolver()));
        });
        using var client = app.CreateClient();
        Assert.Equal(expected, (int)await Drafts(client, Token("valid")));
        Assert.False(probe.Published);
        Assert.Equal(expected == 200 ? "dev" : null, probe.Author);
        Assert.Equal(0, probe.Calls);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task TimeoutAndUnavailableValkeyCannotRevokeAResolvedIdentity()
    {
        var probe = new Probe { Timeout = true };
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b => Setup(b, probe, valkey: "127.0.0.1:1"));
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
        var id = probe.Author;
        Assert.NotNull(id);
        Assert.Null(probe.Profile?.Email);
        probe.Timeout = false;
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
        Assert.Equal(id, probe.Author);
        Assert.Equal("same@example.org", probe.Profile?.Email);
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public async Task DifferentUserInfoEmailCannotVerifyTokenEmail()
    {
        var probe = new Probe { Response = new { sub = "person", email = "other@example.org",
            email_verified = true, preferred_username = " Reader " } };
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b => Setup(b, probe));
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("email")));
        Assert.Equal(new ExternalProfile("same@example.org", null, "Reader"), probe.Profile);
    }

    [Fact]
    public async Task UntrustedUserInfoEndpointNeverReceivesToken()
    {
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b =>
        {
            Setup(b, probe);
            Configure(b, "Enforced", new Discovery(endpoint: "http://other.example/userinfo"));
        });
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
        Assert.Equal(0, probe.Calls);
    }
}
