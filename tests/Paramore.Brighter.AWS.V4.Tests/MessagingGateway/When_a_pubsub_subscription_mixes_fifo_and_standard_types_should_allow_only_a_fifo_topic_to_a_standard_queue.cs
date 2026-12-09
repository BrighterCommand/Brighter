using System;
using Paramore.Brighter.AWS.V4.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Xunit;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

public class SqsSubscriptionTopicAndQueueTypeTests
{
    [Fact]
    public void When_a_fifo_topic_feeds_a_standard_queue_should_create_the_subscription()
    {
        // Act
        var subscription = new SqsSubscription<MyCommand>(
            subscriptionName: new SubscriptionName("fifo-topic-standard-queue"),
            channelName: new ChannelName("fifo-topic-standard-queue"),
            channelType: ChannelType.PubSub,
            routingKey: new RoutingKey("fifo-topic-standard-queue"),
            queueAttributes: new SqsAttributes(type: SqsType.Standard),
            topicAttributes: new SnsAttributes(type: SqsType.Fifo));

        // Assert
        Assert.Equal(SqsType.Fifo, subscription.TopicAttributes.Type);
        Assert.Equal(SqsType.Standard, subscription.QueueAttributes.Type);
    }

    [Fact]
    public void When_a_standard_topic_feeds_a_fifo_queue_should_reject_the_subscription()
    {
        // Act
        var exception = Record.Exception(() => new SqsSubscription<MyCommand>(
            subscriptionName: new SubscriptionName("standard-topic-fifo-queue"),
            channelName: new ChannelName("standard-topic-fifo-queue"),
            channelType: ChannelType.PubSub,
            routingKey: new RoutingKey("standard-topic-fifo-queue"),
            queueAttributes: new SqsAttributes(type: SqsType.Fifo),
            topicAttributes: new SnsAttributes(type: SqsType.Standard)));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public void When_a_point_to_point_fifo_queue_has_no_topic_should_create_the_subscription()
    {
        // Act
        var subscription = new SqsSubscription<MyCommand>(
            subscriptionName: new SubscriptionName("fifo-queue"),
            channelName: new ChannelName("fifo-queue"),
            channelType: ChannelType.PointToPoint,
            routingKey: new RoutingKey("fifo-queue"),
            queueAttributes: new SqsAttributes(type: SqsType.Fifo));

        // Assert
        Assert.Equal(SqsType.Fifo, subscription.QueueAttributes.Type);
    }
}
