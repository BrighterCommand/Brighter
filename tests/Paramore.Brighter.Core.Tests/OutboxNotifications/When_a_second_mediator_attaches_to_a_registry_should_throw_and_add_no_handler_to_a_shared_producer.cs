using System.Collections.Generic;
using System.Transactions;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class SecondMediatorAttachTests
{
    [Test]
    public async Task When_a_second_mediator_attaches_to_a_registry_should_throw_and_add_no_handler_to_a_shared_producer()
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
        await Assert.That(attachSecond).ThrowsExactly<ConfigurationException>();
        await Assert.That(sharedProducer.HandlerCount).IsEqualTo(1);
    }

    private static OutboxProducerMediator<Message, CommittableTransaction> MediatorOver(
        IAmAProducerRegistry producerRegistry, OutboxNotificationRegistry notifications)
        => new(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            notifications: notifications);
}
