#region Licence
/* The MIT License (MIT)
Copyright © 2026 dirtyvanity

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */
#endregion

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
