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
    public const string ProcessorContextKey = "BrighterProcessor";

#if NET10_0_OR_GREATER
    protected override ValueTask<JobScope> CreateJobInstance(TriggerFiredBundle bundle, IScheduler scheduler,
        CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(new JobScope(new QuartzBrighterJob(GetProcessor(scheduler))));
    }
#else
    public override IJob NewJob(TriggerFiredBundle bundle, IScheduler scheduler)
    {
        return new QuartzBrighterJob(GetProcessor(scheduler));
    }
#endif

    private static IAmACommandProcessor GetProcessor(IScheduler scheduler) =>
        scheduler.Context[ProcessorContextKey] as IAmACommandProcessor
        ?? throw new InvalidOperationException("Quartz scheduler context is missing the Brighter command processor.");
}
