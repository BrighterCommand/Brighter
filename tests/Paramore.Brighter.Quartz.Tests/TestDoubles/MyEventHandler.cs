using Paramore.Brighter;

namespace ParamoreBrighter.Quartz.Tests.TestDoubles;

public class MyEventHandler(IDictionary<string, string> receivedMessages, ArrivalSignal handled) : RequestHandler<MyEvent>
{
    public override MyEvent Handle(MyEvent myEvent)
    {
        receivedMessages.Add(nameof(MyEventHandler), myEvent.Id);
        handled.Set();
        return base.Handle(myEvent);
    }
}
