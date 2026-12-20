using Paramore.Brighter;
using Paramore.Brighter.MessageScheduler.Quartz;
using Quartz;
#if NET10_0_OR_GREATER
using Quartz.Extensibility;
using Quartz.Impl;
#else
using Quartz.Simpl;
using Quartz.Spi;
#endif

namespace ParamoreBrighter.Quartz.Tests.TestDoubles;

public class BrighterResolver : PropertySettingJobFactory
{
    public static IAmACommandProcessor Processor { get; set; }

#if NET10_0_OR_GREATER
    protected override ValueTask<JobScope> CreateJobInstance(TriggerFiredBundle bundle, IScheduler scheduler,
        CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(new JobScope(new QuartzBrighterJob(Processor)));
    }
#else
    public override IJob NewJob(TriggerFiredBundle bundle, IScheduler scheduler)
    {
        return new QuartzBrighterJob(Processor);
    }
#endif
}
