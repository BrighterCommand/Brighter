using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Specialized;
using System.Text.Json;
using System.Transactions;
using Paramore.Brighter;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.MessageScheduler.Quartz;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Scheduler.Events;
using Paramore.Brighter.Scheduler.Handlers;
using ParamoreBrighter.Quartz.Tests.TestDoubles;
using Polly;
using Polly.Registry;
using Quartz;
using Quartz.Impl.Matchers;

namespace ParamoreBrighter.Quartz.Tests;

[Collection("Scheduler")]
public class QuartzBrighterJobCompletionTests : IAsyncLifetime
{
    private readonly RoutingKey _routingKey = new($"Test-{Guid.NewGuid():N}");
    private readonly InternalBus _internalBus = new();
    private readonly Dictionary<string, string> _receivedMessages = new();
    private readonly JobOutcomeListener _listener = new();
    private IScheduler _backend = null!;
    private QuartzSchedulerFactory _scheduler = null!;
    private IAmACommandProcessor _processor = null!;

    public async Task InitializeAsync()
    {
        var handlerFactory = new SimpleHandlerFactoryAsync(type =>
        {
            if (type == typeof(MyEventHandlerAsync))
                return new MyEventHandlerAsync(_receivedMessages);
            if (type == typeof(FireSchedulerMessageHandler))
                return new FireSchedulerMessageHandler(_processor);
            return new FireSchedulerRequestHandler(_processor);
        });

        var subscriberRegistry = new SubscriberRegistry();
        subscriberRegistry.RegisterAsync<MyEvent, MyEventHandlerAsync>();
        subscriberRegistry.RegisterAsync<FireSchedulerMessage, FireSchedulerMessageHandler>();
        subscriberRegistry.RegisterAsync<FireSchedulerRequest, FireSchedulerRequestHandler>();

        var policyRegistry = new PolicyRegistry
        {
            [CommandProcessor.RETRYPOLICYASYNC] = Policy.Handle<Exception>().RetryAsync(),
            [CommandProcessor.CIRCUITBREAKERASYNC] =
                Policy.Handle<Exception>().CircuitBreakerAsync(1, TimeSpan.FromMilliseconds(1))
        };

        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            [_routingKey] = new InMemoryMessageProducer(_internalBus,
                NullLoggerFactory.Instance, new Publication { Topic = _routingKey, RequestType = typeof(MyEvent) })
        });

        var messageMapperRegistry = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => new MyEventMessageMapper()),
            new SimpleMessageMapperFactoryAsync(_ => new MyEventMessageMapperAsync()));
        messageMapperRegistry.RegisterAsync<MyEvent, MyEventMessageMapperAsync>();

        var trace = new BrighterTracer(TimeProvider.System);
        var outboxBus = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            messageMapperRegistry,
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            trace,
            new FindPublicationByPublicationTopicOrRequestType(),
            NullLoggerFactory.Instance,
            new InMemoryOutbox(TimeProvider.System) { Tracer = trace });

        _backend = await SchedulerBuilder.Create(new NameValueCollection
            {
                ["quartz.scheduler.instanceName"] = $"job-completion-{Guid.NewGuid():N}"
            })
            .UseDefaultThreadPool(x => x.MaxConcurrency = 5)
            .UseJobFactory<BrighterResolver>()
            .Build()
            .GetScheduler();
        _backend.ListenerManager.AddJobListener(_listener, GroupMatcher<JobKey>.AnyGroup());
        await _backend.Start();

        _scheduler = new QuartzSchedulerFactory(_backend);

        _processor = new CommandProcessor(
            subscriberRegistry,
            handlerFactory,
            new InMemoryRequestContextFactory(),
            policyRegistry,
            new ResiliencePipelineRegistry<string>(),
            outboxBus,
            _scheduler,
            NullLoggerFactory.Instance);

        BrighterResolver.Processor = _processor;
    }

    public Task DisposeAsync() => _backend.Shutdown();

    [Fact]
    public async Task When_a_scheduled_message_is_sent_should_complete_the_job()
    {
        //Arrange
        var req = new MyEvent();
        var message = new Message(
            new MessageHeader { MessageId = req.Id, MessageType = MessageType.MT_EVENT, Topic = _routingKey },
            new MessageBody(JsonSerializer.Serialize(req)));

        //Act
        var scheduler = (IAmAMessageSchedulerAsync)_scheduler.Create(_processor);
        await scheduler.ScheduleAsync(message, TimeSpan.FromMilliseconds(100));
        var jobException = await _listener.Outcome.WaitAsync(TimeSpan.FromSeconds(10));

        //Assert
        Assert.NotEmpty(_internalBus.Stream(_routingKey));
        Assert.Null(jobException);
    }

    [Fact]
    public async Task When_a_scheduled_request_is_sent_should_complete_the_job()
    {
        //Arrange
        var req = new MyEvent();

        //Act
        await _scheduler.CreateAsync(_processor)
            .ScheduleAsync(req, RequestSchedulerType.Send, TimeSpan.FromMilliseconds(100));
        var jobException = await _listener.Outcome.WaitAsync(TimeSpan.FromSeconds(10));

        //Assert
        Assert.Contains(nameof(MyEventHandlerAsync), _receivedMessages);
        Assert.Null(jobException);
    }
}
