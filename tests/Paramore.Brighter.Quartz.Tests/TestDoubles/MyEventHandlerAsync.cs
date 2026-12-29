using Paramore.Brighter;

namespace ParamoreBrighter.Quartz.Tests.TestDoubles;

public class MyEventHandlerAsync(IDictionary<string, string> receivedMessages, ArrivalSignal handled) : RequestHandlerAsync<MyEvent>
{
    public override async Task<MyEvent> HandleAsync(MyEvent command, CancellationToken cancellationToken = default)
    {
        receivedMessages.Add(nameof(MyEventHandlerAsync), command.Id);
        handled.Set();
        return await base.HandleAsync(command, cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
    }
}
