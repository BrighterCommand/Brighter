using System;
using Paramore.Darker.Policies;
using Polly;
using Polly.Registry;
using Polly.Retry;

namespace GreetingsApp.Policies;

public static class GreetingsResiliencePipelines
{
    public static ResiliencePipelineRegistry<string> Create()
    {
        var registry = QueryProcessorBuilderExtensions.DefaultResiliencePipelineRegistry();
        registry.TryAddBuilder(Retry.EXPONENTIAL_RETRYPOLICYASYNC, (builder, _) =>
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 5,
                Delay = TimeSpan.FromMilliseconds(100),
                BackoffType = DelayBackoffType.Exponential
            }));
        return registry;
    }
}
