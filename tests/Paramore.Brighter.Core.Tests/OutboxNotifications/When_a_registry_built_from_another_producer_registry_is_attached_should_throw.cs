using System.Collections.Generic;
using System.Transactions;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class ForeignRegistryAttachTests
{
    [Test]
    public async Task When_a_registry_built_from_another_producer_registry_is_attached_should_throw()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var ownRegistry = ProducerRegistryFor(orders);
        var otherRegistry = ProducerRegistryFor(orders);
        using var notifications = new OutboxNotificationRegistry(ownRegistry);

        //Act
        var attachForeign = () => MediatorOver(otherRegistry, notifications);

        //Assert
        await Assert.That(attachForeign).ThrowsExactly<ConfigurationException>();
        using var attachedToOwn = MediatorOver(ownRegistry, notifications);
    }

    private static ProducerRegistry ProducerRegistryFor(RoutingKey topic)
        => new(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { topic, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = topic }) }
        });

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
