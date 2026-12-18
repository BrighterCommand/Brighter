using System.Collections.Generic;
using System.Transactions;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class SecondMediatorAttachTests
{
    [Fact]
    public void When_a_second_mediator_attaches_to_a_registry_should_throw_and_add_no_handler_to_a_shared_producer()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var sharedProducer = new HandlerCountingConfirmingProducer(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, sharedProducer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        using var first = MediatorOver(producerRegistry, notifications);

        //Act
        var attachSecond = () => MediatorOver(producerRegistry, notifications);

        //Assert
        Assert.Throws<ConfigurationException>(attachSecond);
        Assert.Equal(1, sharedProducer.HandlerCount);
    }

    private static OutboxProducerMediator<Message, CommittableTransaction> MediatorOver(
        IAmAProducerRegistry producerRegistry, OutboxNotificationRegistry notifications)
        => new(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            notifications: notifications);
}
