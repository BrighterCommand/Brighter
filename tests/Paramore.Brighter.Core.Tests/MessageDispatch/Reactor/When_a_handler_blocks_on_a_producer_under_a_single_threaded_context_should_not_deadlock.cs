using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Core.Tests.Tasks.TestDoubles;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.MessageMappers;
using Paramore.Brighter.Observability;
using Paramore.Brighter.ServiceActivator;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.Reactor;

public class ReactorSingleThreadedContextTests
{
    private static readonly TimeSpan s_deadlockTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_timeForDisposeToBlock = TimeSpan.FromMilliseconds(200);

    [Test]
    public async Task When_a_handler_blocks_on_a_producer_under_a_single_threaded_context_should_not_deadlock()
    {
        //Arrange
        var bus = new InternalBus();
        var sentTopic = new RoutingKey("sent-by-the-handler");
        var sentMessage = new Message(new MessageHeader(Id.Random(), sentTopic, MessageType.MT_EVENT), new MessageBody("sent"));

        var producer = new InMemoryMessageProducer(bus, new Publication { Topic = sentTopic })
        {
            UseAsyncPublishConfirmation = true
        };
        var handler = new BlockingProducerHandler(producer, sentMessage);

        var confirmed = false;
        ((ISupportPublishConfirmationAsync)producer).OnMessagePublishedAsync += async _ =>
        {
            await handler.Disposing;
            await Task.Delay(s_timeForDisposeToBlock);
            confirmed = true;
        };

        var reactor = CreateReactor(handler, bus);

        //Act
        var pump = SingleThreadedSynchronizationContext.RunAsync(reactor.Run);
        await pump.WaitAsync(s_deadlockTimeout);

        //Assert
        await Assert.That(handler.Context).IsTypeOf<SingleThreadedSynchronizationContext>();
        await Assert.That(confirmed).IsTrue();
        await Assert.That(bus.Stream(sentTopic)).Contains(sentMessage);
    }

    private static ServiceActivator.Reactor CreateReactor(BlockingProducerHandler handler, InternalBus bus)
    {
        var routingKey = new RoutingKey("received-by-the-reactor");

        var subscriberRegistry = new SubscriberRegistry();
        subscriberRegistry.Register<BlockingProducerCommand, BlockingProducerHandler>();
        var commandProcessor = new CommandProcessor(subscriberRegistry, new SimpleHandlerFactorySync(_ => handler),
            new InMemoryRequestContextFactory(), new PolicyRegistry(), new ResiliencePipelineRegistry<string>(),
            new InMemorySchedulerFactory());

        var mapperRegistry = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => new JsonMessageMapper<BlockingProducerCommand>()), null);
        mapperRegistry.Register<BlockingProducerCommand, JsonMessageMapper<BlockingProducerCommand>>();

        var channel = new Channel(new ChannelName("reactor-channel"), routingKey,
            new InMemoryMessageConsumer(routingKey, bus, new FakeTimeProvider(), ackTimeout: TimeSpan.FromSeconds(1)));

        var command = new BlockingProducerCommand();
        channel.Enqueue(new Message(
            new MessageHeader(command.Id, routingKey, MessageType.MT_COMMAND),
            new MessageBody(JsonSerializer.Serialize(command, JsonSerialisationOptions.Options))));
        channel.Enqueue(MessageFactory.CreateQuitMessage(routingKey));

        return new ServiceActivator.Reactor(commandProcessor, _ => typeof(BlockingProducerCommand), mapperRegistry, null,
            new InMemoryRequestContextFactory(), channel)
        {
            Channel = channel,
            TimeOut = TimeSpan.FromSeconds(5)
        };
    }
}
