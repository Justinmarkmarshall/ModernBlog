using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using ModernBlog.Core.Persistence;
using ModernBlog.Api.Infrastructure;

namespace ModernBlog.IntegrationTests.Api;

public sealed partial class BearerTests
{
    private const string Second = "https://second.example";
    private sealed class Probe : HttpMessageHandler, IStartupFilter
    {
        public int Calls;
        public string? TokenSent;
        public Uri? Endpoint;
        public string? Author;
        public string? Resolved;
        public string? CacheKey;
        public bool Published;
        public bool Timeout;
        public ExternalProfile? Profile;
        public object? Response = new { sub = "person", email = "same@example.org", email_verified = true, name = " Example User " };

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, run) =>
            {
                await run();
                Author = context.RequestServices.GetRequiredService<ICurrentUser>().UserId;
                var identity = context.RequestServices.GetRequiredService<RequestIdentity>();
                Resolved = identity.UserId;
                Profile = identity.Profile;
                Published = context.User.Identity?.IsAuthenticated == true;
                if (Published)
                    CacheKey = ProfileCache.Key(new ExternalKey(
                        context.User.Claims.Single(c => c.Type == "iss").Value,
                        context.User.Claims.Single(c => c.Type == "sub").Value), context.User);
            });
            next(app);
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            TokenSent = request.Headers.Authorization?.Parameter;
            Endpoint = request.RequestUri;
            if (Timeout) return WaitForCancellation(ct);
            return Task.FromResult(Response switch
            {
                HttpStatusCode status => new HttpResponseMessage(status),
                string body => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) },
                _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Response) }
            });
        }

        private static async Task<HttpResponseMessage> WaitForCancellation(CancellationToken ct)
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException();
        }
    }

    private static void Setup(IWebHostBuilder b, Probe probe, string mode = "Enforced", string? valkey = null)
    {
        Configure(b, mode, new Discovery(userInfo: true));
        b.UseSetting("Bearer:Providers:second:Issuer", Second)
            .UseSetting("Bearer:Providers:second:Audience", Audience)
            .UseSetting("Bearer:Providers:second:Scope", "modernblog.api")
            .UseSetting("Bearer:UserInfoTimeoutSeconds", "1")
            .UseSetting("ConnectionStrings:Valkey", valkey ?? "")
            .UseSetting("Bearer:ProfileTtlSeconds", "2");
        b.ConfigureServices(s =>
        {
            s.Configure<JwtBearerOptions>("second", o => o.BackchannelHttpHandler = new Discovery(Second, true));
            s.AddSingleton<IStartupFilter>(probe);
            s.AddHttpClient("UserInfo").ConfigurePrimaryHttpMessageHandler(() => probe);
        });
    }

    private static async Task<HttpStatusCode> Drafts(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync("/api/drafts");
        return response.StatusCode;
    }

    // Issuer is the authorization server, and subs are unique per issuer
    // In this case the Issuer will be the KeyVault modern blog realm
    // So for example Tokens with Subject 12345 and Email justinmarkark@gmail.com would be unique per IdP
    // and therefore should resolve to 2 different identities within the application. However, they do not have 
    // to resolve to different Authors
    [Fact]
    public async Task SameSubjectAndEmail_DifferentIssuers_ResolveDifferentAuthors()
    {
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b => Setup(b, probe));
        using var client = app.CreateClient();
        var token = Token("valid");
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, token));
        var first = probe.Author;
        Assert.NotNull(first);
        Assert.Equal(new ExternalProfile("same@example.org", true, "Example User"), probe.Profile);
        Assert.Equal(token, probe.TokenSent);
        Assert.Equal(new Uri(Issuer + "/userinfo"), probe.Endpoint);
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("complete", Second)));
        Assert.NotNull(probe.Author);
        Assert.NotEqual(first, probe.Author);
        Assert.Equal(1, probe.Calls);
    }

    [Theory]
    [InlineData("Enforced")]
    [InlineData("ReportOnly")]
    public async Task OptionalProfileNeverControlsAuthor(string mode)
    {
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Development", true, "dev", true);
        await using var app = factory.WithWebHostBuilder(b => Setup(b, probe, mode));
        using var client = app.CreateClient();
        foreach (var response in new object[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden,
            HttpStatusCode.InternalServerError, new { sub = "other", email = "wrong@example.org" },
            new { email = "wrong@example.org" }, "{", "[]", new { sub = "person", email = 42 },
            new { sub = "person", email_verified = "true" }, new { sub = "person" } })
        {
            probe.Response = response;
            Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
            Assert.NotNull(probe.Resolved);
            Assert.Equal(mode == "Enforced" ? probe.Resolved : "dev", probe.Author);
            Assert.Equal(new ExternalProfile(null, null, null), probe.Profile);
        }
        probe.Response = new { sub = "person", email = "a@example.org", email_verified = false };
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
        Assert.Equal(new ExternalProfile("a@example.org", false, null), probe.Profile);
        Assert.Equal(11, probe.Calls);
    }

    [Fact]
    public async Task SameEmailDoesNotLinkSubjects()
    {
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b => Setup(b, probe));
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("complete")));
        var first = probe.Author;
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("complete", subject: "Person")));
        Assert.NotEqual(first, probe.Author);
        Assert.Equal(0, probe.Calls);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        Assert.Equal(2, await db.ApplicationUsers.CountAsync());
        Assert.Equal(2, await db.ExternalIdentities.CountAsync());
    }

    private sealed class ValkeyFactAttribute : FactAttribute
    {
        public ValkeyFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MODERNBLOG_TEST_VALKEY")))
                Skip = "Set MODERNBLOG_TEST_VALKEY to a disposable Valkey endpoint.";
        }
    }

    [ValkeyFact]
    public async Task ValkeyIsolatesContextExpiresAndCannotBypassValidation()
    {
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b =>
            Setup(b, probe, valkey: Environment.GetEnvironmentVariable("MODERNBLOG_TEST_VALKEY")));
        using var client = app.CreateClient();
        var id = Guid.NewGuid().ToString();
        var token = Token("valid", client: id);
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, token));
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, token));
        Assert.Equal(1, probe.Calls);
        Assert.Equal(new ExternalProfile("same@example.org", true, "Example User"), probe.Profile);
        Assert.Equal(HttpStatusCode.Unauthorized, await Drafts(client, Token("expired", client: id)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Drafts(client, Token("forged", client: id)));
        Assert.Equal(1, probe.Calls);
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid", Second, id)));
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid", client: id + "2")));
        Assert.Equal(3, probe.Calls);
        await using var redis = await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync(
            Environment.GetEnvironmentVariable("MODERNBLOG_TEST_VALKEY")!);
        var stored = await redis.GetDatabase().StringGetAsync(probe.CacheKey!);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(probe.Profile), (string?)stored);
        Assert.DoesNotContain(token, (string)stored!);
        await redis.GetDatabase().StringSetAsync(probe.CacheKey!, "{", TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid", client: id + "2")));
        Assert.Equal(4, probe.Calls);
        await Task.Delay(2200);
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, token));
        Assert.Equal(5, probe.Calls);
    }
}
