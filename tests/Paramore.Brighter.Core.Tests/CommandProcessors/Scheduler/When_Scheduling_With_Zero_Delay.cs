using System;
using System.Collections.Generic;
using System.Threading;
using System.Transactions;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Scheduler.Events;
using Paramore.Brighter.Scheduler.Handlers;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.CommandProcessors.Scheduler;

public class InMemoryScheduledTimerZeroDelayTests
{
    private readonly CommandProcessor _commandProcessor;
    private readonly FakeTimeProvider _timeProvider;
    private readonly ManualResetEventSlim _ran = new(false);
    private int _handlerThreadId = -1;

    public InMemoryScheduledTimerZeroDelayTests()
    {
        var routingKey = new RoutingKey("MyCommand");
        _timeProvider = new FakeTimeProvider();
        _timeProvider.SetUtcNow(DateTimeOffset.UtcNow);

        var registry = new SubscriberRegistry();
        registry.RegisterAsync<FireSchedulerRequest, FireSchedulerRequestHandler>();
        registry.Register<MyCommand, ThreadCapturingCommandHandler>();
        var handlerFactory = new SimpleHandlerFactory(
            _ => new ThreadCapturingCommandHandler(tid =>
            {
                _handlerThreadId = tid;
                _ran.Set();
            }),
            _ => new FireSchedulerRequestHandler(_commandProcessor!));

        var messageMapperRegistry = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => new MyCommandMessageMapper()),
            null);
        messageMapperRegistry.Register<MyCommand, MyCommandMessageMapper>();

        var internalBus = new InternalBus();
        var producer = new InMemoryMessageProducer(internalBus, new Publication { Topic = routingKey, RequestType = typeof(MyCommand) });
        var resiliencePipelineRegistry = new ResiliencePipelineRegistry<string>().AddBrighterDefault();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer> { { routingKey, producer } });
        var tracer = new BrighterTracer(_timeProvider);
        var outbox = new InMemoryOutbox(_timeProvider) { Tracer = tracer };

        IAmAnOutboxProducerMediator bus = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            resiliencePipelineRegistry,
            messageMapperRegistry,
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox);

        _commandProcessor = new CommandProcessor(
            registry,
            handlerFactory,
            new InMemoryRequestContextFactory(),
            new DefaultPolicy(),
            resiliencePipelineRegistry,
            bus,
            new InMemorySchedulerFactory { TimeProvider = _timeProvider });
        PipelineBuilder<MyCommand>.ClearPipelineCache();
        PipelineBuilder<FireSchedulerRequest>.ClearPipelineCache();
    }

    [Test]
    public async Task When_scheduling_with_zero_delay_callback_should_not_run_inline_on_caller_thread()
    {
        var callerThreadId = Environment.CurrentManagedThreadId;

        _commandProcessor.Send(TimeSpan.Zero, new MyCommand { Value = "zero-delay" });

        await Assert.That(_ran.Wait(TimeSpan.FromSeconds(5))).IsTrue().Because("Expected scheduled command to run.");
        await Assert.That(_handlerThreadId).IsNotEqualTo(callerThreadId);
    }

    private sealed class ThreadCapturingCommandHandler(Action<int> onHandle) : RequestHandler<MyCommand>
    {
        public override MyCommand Handle(MyCommand command)
        {
            onHandle(Environment.CurrentManagedThreadId);
            return base.Handle(command);
        }
    }
}
