using System.Collections.Concurrent;

namespace Paramore.Brighter.TickerQ.Tests.TestDoubles;

public class MyEventHandler(ConcurrentDictionary<string, string> receivedMessages, ArrivalLog handled) : RequestHandler<MyEventSync>
{
    public override MyEventSync Handle(MyEventSync myEvent)
    {
        receivedMessages[myEvent.Id] = nameof(MyEventHandler);
        handled.Record(myEvent.Id);
        return base.Handle(myEvent);
    }
}
