using TUnit.Core;
using TUnit.Core.Helpers;

[assembly: ParallelLimiter<ProcessorCountParallelLimit>]

namespace Paramore.Brighter.RMQ.Async.Tests;

public static class GlobalSetup
{
    [BeforeEvery(HookType.Test)]
    public static void IsolateTestBaggage(TestContext context)
    {
        // RabbitMQ propagates ambient baggage. Keep the runner's test ID out of message headers.
        context.Activity?.SetBaggage(TUnitActivitySource.TagTestId, null);
    }
}
