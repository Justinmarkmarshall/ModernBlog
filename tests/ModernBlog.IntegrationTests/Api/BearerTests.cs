using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace ModernBlog.IntegrationTests.Api;

public sealed partial class BearerTests
{
    private const string Issuer = "https://issuer.example/oauth2/default";
    private const string Audience = "api://blog";
    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "one" };
    private static readonly RsaSecurityKey Other = new(RSA.Create(2048)) { KeyId = "two" };

    private sealed class Discovery(string issuer = Issuer, bool userInfo = false, string? endpoint = null) : HttpMessageHandler
    {
        public RsaSecurityKey Current = Key;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = Current.Rsa.ExportParameters(false);
            object document = request.RequestUri!.AbsoluteUri switch
            {
                var url when url == issuer + "/.well-known/openid-configuration" => new { issuer, jwks_uri = issuer + "/keys", userinfo_endpoint = endpoint ?? (userInfo ? issuer + "/userinfo" : null) },
                var url when url == issuer + "/keys" => new { keys = new[] { new {
                    kty = "RSA", kid = Current.KeyId, use = "sig", alg = "RS256",
                    n = Base64UrlEncoder.Encode(key.Modulus!), e = Base64UrlEncoder.Encode(key.Exponent!)
                } } },
                _ => throw new InvalidOperationException()
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(document) });
        }
    }

    private static string Token(string scenario, string issuer = Issuer, string? client = null, string subject = "person")
    {
        var now = DateTime.UtcNow;
        var claims = new JwtPayload
        {
            ["SUB"] = "case-variant",
            ["iss"] = scenario == "issuer" ? "https://other.example" : issuer,
            ["aud"] = scenario == "audience" ? "other" : Audience,
            ["sub"] = scenario == "blank" ? " " : subject,
            ["scp"] = new[] { "openid", "modernblog.api" },
            ["exp"] = EpochTime.GetIntDate(now.AddMinutes(scenario == "expired" ? -5 : 5))
        };
        if (client != null) claims["azp"] = client;
        if (scenario is "email" or "complete") claims["email"] = "same@example.org";
        if (scenario == "complete")
        {
            claims["email_verified"] = true;
            claims["name"] = " Example User ";
        }
        if (scenario == "refresh") claims["jti"] = Guid.NewGuid().ToString();
        if (scenario == "extraScope") claims["scp"] = new[] { "openid", "modernblog.api", "profile" };
        if (scenario == "extraAudience") claims["aud"] = new[] { Audience, "api://other" };
        switch (scenario)
        {
            case "missingIssuer": claims.Remove("iss"); break;
            case "missingSubject": claims.Remove("sub"); break;
            case "missingAudience": claims.Remove("aud"); break;
            case "missingExpiry": claims.Remove("exp"); break;
            case "future": claims["nbf"] = EpochTime.GetIntDate(now.AddMinutes(2)); break;
            case "id": claims["aud"] = "spa"; claims.Remove("scp"); break;
            case "noScope": claims.Remove("scp"); break;
            case "markedId": claims["token_use"] = "id"; break;
            case "keycloak": claims.Remove("scp"); claims["scope"] = "openid modernblog.api"; claims["typ"] = "Bearer"; break;
        }
        var header = new JwtHeader(scenario == "unsigned" ? null :
            new SigningCredentials(scenario is "other" or "forged" ? Other : Key, SecurityAlgorithms.RsaSha256));
        if (scenario == "badType") header["typ"] = "id+jwt";
        if (scenario == "forged") header["kid"] = Key.KeyId;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(header, claims));
    }

    private static void Configure(IWebHostBuilder builder, string mode, Discovery discovery)
    {
        builder.UseSetting("Bearer:Mode", mode)
            .UseSetting("Bearer:Providers:local:Issuer", Issuer)
            .UseSetting("Bearer:Providers:local:Audience", Audience)
            .UseSetting("Bearer:Providers:local:Scope", "modernblog.api");
        builder.ConfigureServices(s => s.Configure<JwtBearerOptions>("local", o => o.BackchannelHttpHandler = discovery));
    }

    [Theory]
    [InlineData("Development", "localhost", true, true)]
    [InlineData("Development", "localhost", false, false)]
    [InlineData("Development", "example.com", true, false)]
    [InlineData("Testing", "localhost", true, false)]
    [InlineData("Production", "localhost", true, false)]
    public async Task LocalDiscoveryRequiresDevelopmentLoopbackAndOptIn(
        string environment, string host, bool optIn, bool allowed)
    {
        await using var factory = ApiFactory.Create(environment);
        await using var app = factory.WithWebHostBuilder(b => b
            .UseSetting("Bearer:Mode", "Enforced")
            .UseSetting("Bearer:Providers:test:Issuer", $"http://{host}:8080/realms/modernblog")
            .UseSetting("Bearer:Providers:test:AllowInsecureLocalhost", optIn.ToString())
            .UseSetting("Bearer:Providers:test:Audience", Audience)
            .UseSetting("Bearer:Providers:test:Scope", "modernblog.api"));
        if (!allowed)
        {
            Assert.Throws<InvalidOperationException>(() => app.CreateClient());
            return;
        }
        var options = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<JwtBearerOptions>>().Get("test");
        Assert.False(options.RequireHttpsMetadata);
        await Assert.ThrowsAsync<HttpRequestException>(() => options.Backchannel.GetAsync("http://example.invalid/keys"));
    }

    [Fact]
    public async Task EnforcedChecksAccessTokensUsingDiscovery()
    {
        await using var factory = ApiFactory.Create("Development", true, "owner", true);
        var discovery = new Discovery();
        await using var app = factory.WithWebHostBuilder(b => Configure(b, "Enforced", discovery));
        var client = app.CreateClient();
        foreach (var scenario in new[] { "missing", "malformed", "unsigned", "other", "forged", "issuer", "audience",
            "expired", "future", "missingExpiry", "missingIssuer", "missingSubject", "missingAudience",
            "blank", "id", "noScope", "markedId", "badType", "valid", "keycloak" })
        {
            client.DefaultRequestHeaders.Authorization = scenario == "missing" ? null :
                new AuthenticationHeaderValue("Bearer", scenario == "malformed" ? "bad" : Token(scenario));
            var response = await client.GetAsync("/api/drafts");
            var expected = scenario is "valid" or "keycloak" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized;
            Assert.True(response.StatusCode == expected, $"{scenario}: {response.StatusCode}");
        }
    }

    [Fact]
    public async Task UnknownKeyTriggersDiscoveryRefreshWithoutRestart()
    {
        await using var factory = ApiFactory.Create("Development", true, "owner", true);
        var discovery = new Discovery();
        await using var app = factory.WithWebHostBuilder(b => Configure(b, "Enforced", discovery));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token("valid"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/drafts")).StatusCode);

        discovery.Current = Other;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token("other"));
        // ConfigurationManager refreshes asynchronously after a key miss.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            using var response = await client.GetAsync("/api/drafts");
            if (response.IsSuccessStatusCode) return;
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            await Task.Delay(50);
        }
        Assert.Fail("The rotated JWKS was not picked up.");
    }

    [Theory]
    [InlineData("Development", "ReportOnly", true, 200)]
    [InlineData("Development", "ReportOnly", false, 401)]
    [InlineData("Development", "Disabled", true, 200)]
    [InlineData("Testing", "ReportOnly", true, 401)]
    [InlineData("Production", "Enforced", true, 401)]
    public async Task ExistingBoundaryRemains(string environment, string mode, bool enabled, int status)
    {
        await using var factory = ApiFactory.Create(environment, true, "owner", enabled);
        await using var app = factory.WithWebHostBuilder(b => Configure(b, mode, new Discovery()));
        var client = app.CreateClient();
        foreach (var scenario in new[] { "missing", "expired", "valid" })
        {
            var token = scenario == "missing" ? null : Token(scenario);
            client.DefaultRequestHeaders.Authorization = token == null ? null : new AuthenticationHeaderValue("Bearer", token);
            // Phase 3B provisions a real author only for a valid bearer in Enforced.
            var provisioned = mode == "Enforced" && scenario == "valid";
            Assert.Equal(provisioned ? 200 : status, (int)(await client.GetAsync("/api/drafts")).StatusCode);
        }
    }

    [Theory]
    [InlineData("Production", "Disabled")]
    [InlineData("Staging", "ReportOnly")]
    [InlineData("Production", "ReportOnly")]
    [InlineData("Testing", "Disabled")]
    [InlineData("Development", "Typo")]
    public async Task UnsafeModesFailStartup(string environment, string mode)
    {
        await using var factory = ApiFactory.Create(environment);
        await using var app = factory.WithWebHostBuilder(b => Configure(b, mode, new Discovery()));
        Assert.Throws<InvalidOperationException>(() => app.CreateClient());
    }
}
