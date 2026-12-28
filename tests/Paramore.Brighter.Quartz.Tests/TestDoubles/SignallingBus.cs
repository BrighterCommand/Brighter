using Paramore.Brighter;

namespace ParamoreBrighter.Quartz.Tests.TestDoubles;

/// <summary>
/// An <see cref="InternalBus"/> that signals when the first message has been enqueued.
/// </summary>
public class SignallingBus : IAmABus
{
    private readonly InternalBus _bus = new();

    public ArrivalSignal MessageArrived { get; } = new();

    public void Enqueue(Message message, TimeSpan? timeout = null)
    {
        _bus.Enqueue(message, timeout);
        MessageArrived.Set();
    }

    public Message Dequeue(RoutingKey topic, TimeSpan? timeout = null) => _bus.Dequeue(topic, timeout);

    public IEnumerable<Message> Stream(RoutingKey topic) => _bus.Stream(topic);
}
