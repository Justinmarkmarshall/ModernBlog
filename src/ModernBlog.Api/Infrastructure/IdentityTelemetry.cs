using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace ModernBlog.Api.Infrastructure;

internal sealed class IdentityTelemetry(BearerRollout rollout, ILogger<IdentityTelemetry> logger)
{
    private static readonly Meter Meter = new("ModernBlog.Authentication");
    private static readonly Counter<long> Resolution = Meter.CreateCounter<long>("modernblog.identity.resolution");
    private static readonly Counter<long> UserInfo = Meter.CreateCounter<long>("modernblog.identity.userinfo");
    private static readonly Counter<long> Cache = Meter.CreateCounter<long>("modernblog.identity.profile_cache");
    private static readonly Histogram<double> ResolutionTime = Meter.CreateHistogram<double>("modernblog.identity.resolution.duration", "ms");
    private static readonly Histogram<double> UserInfoTime = Meter.CreateHistogram<double>("modernblog.identity.userinfo.duration", "ms");

    public void ResolutionResult(string outcome, long start, bool failed = false) =>
        Record(Resolution, outcome, failed, ResolutionTime, start);

    public void UserInfoResult(string outcome, long start) =>
        Record(UserInfo, outcome, outcome != "success", UserInfoTime, start);

    public void CacheResult(string outcome, bool failed = false) => Record(Cache, outcome, failed);

    private void Record(Counter<long> counter, string outcome, bool failed,
        Histogram<double>? duration = null, long start = 0)
    {
        var tags = new TagList { { "mode", rollout.Mode }, { "outcome", outcome } };
        counter.Add(1, tags);
        duration?.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds, tags);
        logger.Log(failed ? LogLevel.Warning : LogLevel.Debug,
            "{Operation} in {Mode} returned {Outcome}", counter.Name, rollout.Mode, outcome);
    }
}
