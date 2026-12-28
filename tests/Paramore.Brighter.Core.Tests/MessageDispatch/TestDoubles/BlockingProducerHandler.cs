using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;

/// <summary>
/// Sends a message, then disposes the producer, which blocks until the send has been confirmed.
/// </summary>
public class BlockingProducerHandler(InMemoryMessageProducer producer, Message message) : RequestHandler<BlockingProducerCommand>
{
    private readonly TaskCompletionSource _disposing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Disposing => _disposing.Task;

    public SynchronizationContext? Context { get; private set; }

    public override BlockingProducerCommand Handle(BlockingProducerCommand command)
    {
        Context = SynchronizationContext.Current;

        producer.Send(message);
        _disposing.SetResult();
        producer.Dispose();

        return base.Handle(command);
    }
}
