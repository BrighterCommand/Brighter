namespace Paramore.Brighter.TickerQ.Tests.TestDoubles;

/// <summary>
/// An <see cref="InternalBus"/> that records the arrival of each message.
/// </summary>
public class SignallingBus : IAmABus
{
    private readonly InternalBus _bus = new();

    public ArrivalLog Arrivals { get; } = new();

    public void Enqueue(Message message, TimeSpan? timeout = null)
    {
        _bus.Enqueue(message, timeout);
        Arrivals.Record(message.Id);
    }

    public Message Dequeue(RoutingKey topic, TimeSpan? timeout = null) => _bus.Dequeue(topic, timeout);

    public IEnumerable<Message> Stream(RoutingKey topic) => _bus.Stream(topic);
}
