using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModernBlog.Api.Infrastructure;

namespace ModernBlog.IntegrationTests.Api;

public sealed partial class BearerTests
{
    private sealed class CapturedLogs : ILoggerProvider, ILogger
    {
        public ConcurrentBag<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel level) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, error) + error);
    }

    [Fact]
    public async Task LogsContainOutcomesWithoutCredentialsOrProfileData()
    {
        var probe = new Probe();
        var logs = new CapturedLogs();
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b =>
        {
            Setup(b, probe);
            b.ConfigureLogging(logging => logging.AddProvider(logs)
                .AddFilter<CapturedLogs>("ModernBlog.Api.Infrastructure", LogLevel.Debug));
        });
        using var client = app.CreateClient();
        var token = Token("valid");
        var invalid = Token("forged");
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, token));
        probe.Response = new { sub = "private-subject", email = "hidden@example.org" };
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, token));
        Assert.Equal(HttpStatusCode.Unauthorized, await Drafts(client, invalid));
        Assert.Contains(logs.Messages, message => message.Contains("subject_mismatch"));
        Assert.Contains(logs.Messages, message => message.Contains("modernblog.identity.resolution"));
        foreach (var value in new[] { token, invalid, "same@example.org", "hidden@example.org",
                     "Example User", "private-subject" })
            Assert.DoesNotContain(logs.Messages, message => message.Contains(value, StringComparison.Ordinal));
    }

    private sealed class TestCache : IProfileCache
    {
        private readonly Dictionary<string, ExternalProfile> entries = new();
        public int Reads;
        public Task<ExternalProfile?> ReadAsync(string key)
        {
            Reads++;
            return Task.FromResult(entries.GetValueOrDefault(key));
        }

        public Task WriteAsync(string key, ExternalProfile profile)
        {
            entries[key] = profile;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task OnlyEquivalentValidatedContextsShareProfiles()
    {
        var probe = new Probe();
        var cache = new TestCache();
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b =>
        {
            Setup(b, probe);
            b.ConfigureServices(s => s.AddSingleton<IProfileCache>(cache));
        });
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("refresh")));
        Assert.Equal(1, probe.Calls);
        Assert.Equal(HttpStatusCode.Unauthorized, await Drafts(client, Token("forged")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Drafts(client, Token("expired")));
        Assert.Equal(2, cache.Reads);
        foreach (var token in new[] { Token("extraScope"), Token("extraAudience"), Token("valid", Second),
            Token("valid", client: "different"), Token("valid", subject: "different") })
            Assert.Equal(HttpStatusCode.OK, await Drafts(client, token));
        Assert.Equal(6, probe.Calls);
        Assert.Null(probe.Profile?.Email);
        // The last response had the wrong subject and must not be cached.
        Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid", subject: "different")));
        Assert.Equal(7, probe.Calls);
    }

    [Fact]
    public async Task IdentityMetricsDistinguishOutcomesWithoutPersonalClaims()
    {
        using var listener = new MeterListener();
        var outcomes = new ConcurrentBag<string>();
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Name.StartsWith("modernblog.identity.")) source.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
        {
            foreach (var tag in tags)
                if (tag.Key == "outcome") outcomes.Add(instrument.Name + "/" + tag.Value);
        });
        listener.Start();
        var probe = new Probe();
        await using var factory = ApiFactory.Create("Testing", true);
        await using var app = factory.WithWebHostBuilder(b => Setup(b, probe));
        using var client = app.CreateClient();
        foreach (var response in new object[] { probe.Response!, new { sub = "wrong" }, "{", HttpStatusCode.Forbidden })
        {
            probe.Response = response;
            Assert.Equal(HttpStatusCode.OK, await Drafts(client, Token("valid")));
        }
        Assert.Contains("modernblog.identity.resolution/created", outcomes);
        Assert.Contains("modernblog.identity.resolution/resolved", outcomes);
        Assert.Contains("modernblog.identity.profile_cache/disabled", outcomes);
        foreach (var reason in new[] { "success", "subject_mismatch", "malformed_response", "http_403" })
            Assert.Contains("modernblog.identity.userinfo/" + reason, outcomes);
        Assert.DoesNotContain(outcomes, item => item.Contains("person") || item.Contains('@'));
    }
}
