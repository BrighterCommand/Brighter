using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Net.Mime;
using System.Threading.Tasks;
using Amazon.SimpleNotificationService.Model;
using Paramore.Brighter.AWS.V4.Tests.Helpers;
using Paramore.Brighter.AWS.V4.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Xunit;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway.Sns.Fifo.Proactor;

[Trait("Category", "AWS")]
public class SnsFifoTopicToStandardQueueValidateByArnTestsAsync : IAsyncDisposable, IDisposable
{
    private readonly Message _message;
    private readonly SqsSubscription<MyCommand> _validatingSubscription;
    private readonly SnsMessageProducer _messageProducer;
    private readonly ChannelFactory _channelFactory;
    private readonly ChannelFactory _validatingChannelFactory;

    public SnsFifoTopicToStandardQueueValidateByArnTestsAsync()
    {
        // Arrange
        var awsConnection = GatewayFactory.CreateFactory();
        var channelName = $"Fifo-To-Std-Tests-{Guid.NewGuid().ToString()}".Truncate(45);
        var routingKey = new RoutingKey($"Fifo-To-Std-Tests-{Guid.NewGuid().ToString()}".Truncate(45));
        var topicAttributes = new SnsAttributes(type: SqsType.Fifo, tags: [new Tag { Key = "Environment", Value = "Test" }]);
        var queueAttributes = new SqsAttributes(type: SqsType.Standard, tags: new Dictionary<string, string> { { "Environment", "Test" } });

        //create the FIFO topic, the Standard queue and the subscription between them
        _channelFactory = new ChannelFactory(awsConnection, loggerFactory: NullLoggerFactory.Instance);
        _channelFactory.CreateAsyncChannel(new SqsSubscription<MyCommand>(
            subscriptionName: new SubscriptionName(channelName),
            channelName: new ChannelName(channelName),
            channelType: ChannelType.PubSub,
            routingKey: routingKey,
            queueAttributes: queueAttributes,
            topicAttributes: topicAttributes,
            messagePumpType: MessagePumpType.Proactor,
            makeChannels: OnMissingChannel.Create));

        var topicArn = FindTopicArn(awsConnection, routingKey.ToValidSNSTopicName(true)).Result;

        //a FIFO topic's ARN ends in .fifo, though the queue that validates it is Standard
        _validatingChannelFactory = new ChannelFactory(awsConnection, loggerFactory: NullLoggerFactory.Instance);
        _validatingSubscription = new SqsSubscription<MyCommand>(
            subscriptionName: new SubscriptionName(channelName),
            channelName: new ChannelName(channelName),
            channelType: ChannelType.PubSub,
            routingKey: new RoutingKey(topicArn),
            queueAttributes: queueAttributes,
            topicAttributes: topicAttributes,
            messagePumpType: MessagePumpType.Proactor,
            findTopicBy: TopicFindBy.Arn,
            makeChannels: OnMissingChannel.Validate);

        _messageProducer = new SnsMessageProducer(
            awsConnection,
            new SnsPublication
            {
                Topic = routingKey,
                TopicArn = topicArn,
                FindTopicBy = TopicFindBy.Arn,
                MakeChannels = OnMissingChannel.Validate,
                TopicAttributes = topicAttributes
            }, loggerFactory: NullLoggerFactory.Instance);

        _message = new Message(
            new MessageHeader(Guid.NewGuid().ToString(), routingKey, MessageType.MT_COMMAND,
                correlationId: Guid.NewGuid().ToString(), contentType: new ContentType(MediaTypeNames.Text.Plain),
                partitionKey: $"MessageGroup{Guid.NewGuid():N}"),
            new MessageBody("test content one"));
    }

    [Fact]
    public async Task When_a_fifo_topic_feeds_a_standard_queue_should_validate_the_topic_by_arn_async()
    {
        // Act
        var channel = await _validatingChannelFactory.CreateAsyncChannelAsync(_validatingSubscription);

        await _messageProducer.SendAsync(_message);

        var messageReceived = await channel.ReceiveAsync(TimeSpan.FromMilliseconds(10000));

        await channel.AcknowledgeAsync(messageReceived);

        // Assert
        Assert.Equal(_message.Id, messageReceived.Id);
        Assert.Equal(_message.Body.Value, messageReceived.Body.Value);
    }

    private static async Task<string> FindTopicArn(AWSMessagingGatewayConnection connection, string topicName)
    {
        using var snsClient = new AWSClientFactory(connection).CreateSnsClient();
        var topicResponse = await snsClient.FindTopicAsync(topicName);
        return topicResponse.TopicArn;
    }

    public void Dispose()
    {
        //Clean up resources that we have created
        _channelFactory.DeleteTopicAsync().Wait();
        _channelFactory.DeleteQueueAsync().Wait();
        _messageProducer.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await _channelFactory.DeleteTopicAsync();
        await _channelFactory.DeleteQueueAsync();
        await _messageProducer.DisposeAsync();
    }
}
