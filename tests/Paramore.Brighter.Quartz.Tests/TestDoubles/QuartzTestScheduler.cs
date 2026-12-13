#nullable enable

using System.Collections.Specialized;
using Quartz;
#if !NET10_0_OR_GREATER
using Quartz.Impl.Matchers;
#endif

namespace ParamoreBrighter.Quartz.Tests.TestDoubles;

/// <summary>
/// Builds the in-memory Quartz scheduler the tests run against. net10.0 uses Quartz 4, which builds schedulers
/// with <c>QuartzSchedulerBuilder</c>; the other targets use Quartz 3's <c>SchedulerBuilder</c>.
/// </summary>
public static class QuartzTestScheduler
{
    public static async Task<IScheduler> CreateAsync(
        string? instanceName = null,
        int? maxConcurrency = null,
        bool useBrighterResolver = true,
        IJobListener? jobListener = null)
    {
        var properties = new NameValueCollection();
        if (instanceName is not null)
            properties["quartz.scheduler.instanceName"] = instanceName;

#if NET10_0_OR_GREATER
        var scheduler = await QuartzSchedulerBuilder.Create(quartz =>
            {
                if (maxConcurrency.HasValue)
                    quartz.UseDefaultThreadPool(maxConcurrency.Value);
                if (useBrighterResolver)
                    quartz.UseJobFactory<BrighterResolver>();
            })
            .UseProperties(properties)
            .BuildScheduler(CancellationToken.None);

        if (jobListener is not null)
            scheduler.ListenerManager.AddJobListener(jobListener, [GroupMatcher<JobKey>.AnyGroup()]);
#else
        var builder = SchedulerBuilder.Create(properties);
        if (maxConcurrency.HasValue)
            builder.UseDefaultThreadPool(x => x.MaxConcurrency = maxConcurrency.Value);
        if (useBrighterResolver)
            builder.UseJobFactory<BrighterResolver>();

        var scheduler = await builder.Build().GetScheduler();

        if (jobListener is not null)
            scheduler.ListenerManager.AddJobListener(jobListener, GroupMatcher<JobKey>.AnyGroup());
#endif

        return scheduler;
    }
}
