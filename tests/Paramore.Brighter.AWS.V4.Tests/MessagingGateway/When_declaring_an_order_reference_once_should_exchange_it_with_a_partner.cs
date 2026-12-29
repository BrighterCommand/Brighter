#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.AWS.V4.Tests.Helpers;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[Property("Category", "AWS")]
public class SnsDeclarativeMappingTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_declaring_an_order_reference_once_should_exchange_it_with_a_partner(bool raw)
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Reader-{Guid.NewGuid():N}");
        var topicName = reaper.TrackTopic($"Wire-Writer-{Guid.NewGuid():N}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var mapping = new WireMessageMapping()
            .Map(WireField.CorrelationId, WireTarget.Attribute("order-reference"))
            .Map(WireField.TraceState, WireTarget.Body("metadata", "trace"))
            .Map(WireField.Subject, WireTarget.Bag("kind"));
        var subscription = new SqsSubscription(new SubscriptionName(queueName), new ChannelName(queueName),
            ChannelType.PubSub, new RoutingKey(topicName), requestType: typeof(Command),
            messagePumpType: MessagePumpType.Proactor, queueAttributes: new SqsAttributes(rawMessageDelivery: raw))
        {
            WireMapping = mapping
        };
        try
        {
            await using var channel = await new ChannelFactory(connection).CreateAsyncChannelAsync(subscription, timeout.Token);
            string? mappedReference = null;
            string? mappedTrace = null;
            bool? mappedCorrelationId = null;
            using var producer = new SnsMessageProducer(connection, new SnsPublication
            {
                Topic = new RoutingKey(topicName), WireMapping = mapping,
                MapToWire = (brighter, request) =>
                {
                    mappedReference = request.MessageAttributes["order-reference"].StringValue;
                    mappedCorrelationId = request.MessageAttributes.ContainsKey("correlation-id");
                    using var json = System.Text.Json.JsonDocument.Parse(request.Message);
                    mappedTrace = json.RootElement.GetProperty("metadata").GetProperty("trace").GetString();
                    return request;
                }
            });
            var message = new Message(new MessageHeader(Id.Random(), new RoutingKey(topicName), MessageType.MT_EVENT,
                traceState: new TraceState("orders=west"), correlationId: new Id("order-23"), subject: "A26925DB-A5E2-4353-92B9-158DCF64868F"),
                new MessageBody("""{"order":42}"""));

            //Act
            await producer.SendAsync(message, timeout.Token);
            var result = await channel.ReceiveAsync(TimeSpan.FromSeconds(10), timeout.Token);

            //Assert
            await Assert.That(mappedReference).IsEqualTo("order-23");
            await Assert.That(mappedCorrelationId).IsEqualTo(false);
            await Assert.That(mappedTrace).IsEqualTo("orders=west");
            await Assert.That(result.Header.CorrelationId.Value).IsEqualTo("order-23");
            await Assert.That(result.Header.TraceState?.Value).IsEqualTo("orders=west");
            await Assert.That(result.Header.Subject).IsEqualTo("A26925DB-A5E2-4353-92B9-158DCF64868F");
            await channel.AcknowledgeAsync(result, timeout.Token);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(false, false)]
    public async Task When_a_decoder_handles_a_foreign_packet_should_deliver_its_message_and_settle_the_original(bool raw, bool hasAlias)
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Partner-{Guid.NewGuid():N}.fifo");
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var queue = await sqs.CreateQueueAsync(new Amazon.SQS.Model.CreateQueueRequest
            {
                QueueName = queueName, Attributes = new() { ["FifoQueue"] = "true" }
            }, timeout.Token);
            await sqs.SendMessageAsync(new Amazon.SQS.Model.SendMessageRequest
            {
                QueueUrl = queue.QueueUrl, MessageBody = "foreign|42",
                MessageGroupId = "broker-group", MessageDeduplicationId = Guid.NewGuid().ToString()
            }, timeout.Token);
            var subscription = new SqsSubscription<Command>(channelName: new ChannelName(queue.QueueUrl),
                channelType: ChannelType.PointToPoint, findQueueBy: QueueFindBy.Url,
                queueAttributes: new SqsAttributes(rawMessageDelivery: raw), makeChannels: OnMissingChannel.Assume,
                messagePumpType: MessagePumpType.Proactor)
            {
                WireMapping = new WireMessageMapping().Map(WireField.PartitionKey, WireTarget.Bag("partner-group")),
                MapFromWire = delivery =>
                {
                    delivery.ReceiptHandle = "wrong-handle";
                    var header = new MessageHeader(new Id(delivery.Body.Split('|')[1]), new RoutingKey(queueName),
                        MessageType.MT_COMMAND);
                    if (hasAlias) header.Bag["partner-group"] = "logical-group";
                    return new Message(header, new MessageBody(delivery.Body));
                }
            };
            await using var consumer = new SqsMessageConsumerFactory(connection).CreateAsync(subscription);

            //Act
            var message = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();

            //Assert
            await Assert.That(message.Header.PartitionKey.Value).IsEqualTo(hasAlias ? "logical-group" : "broker-group");
            await Assert.That(message.Id.Value).IsEqualTo("42");
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
            await Assert.That(message.Header.MessageType).IsEqualTo(MessageType.MT_COMMAND);
#pragma warning restore CS0618
            await Assert.That(message.Body.Value).IsEqualTo("foreign|42");
            await Assert.That(await Assert.That(message.Header.Bag["ReceiptHandle"]).IsTypeOf<string>()).IsNotEqualTo("wrong-handle");
            await consumer.AcknowledgeAsync(message, timeout.Token);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
