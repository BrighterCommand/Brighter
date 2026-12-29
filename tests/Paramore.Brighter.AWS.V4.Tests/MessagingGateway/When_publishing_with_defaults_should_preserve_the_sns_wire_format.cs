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
public class DefaultSnsWireFormatTests
{
    [Test]
    public async Task When_publishing_with_defaults_should_preserve_the_sns_wire_format()
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Reader-{Guid.NewGuid():N}");
        var topicName = reaper.TrackTopic($"Wire-Writer-{Guid.NewGuid():N}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var subscription = new SqsSubscription(new SubscriptionName(queueName), new ChannelName(queueName),
            ChannelType.PubSub, new RoutingKey(topicName), requestType: typeof(Command),
            messagePumpType: MessagePumpType.Proactor, queueAttributes: new SqsAttributes(rawMessageDelivery: true));
        try
        {
            await using var channel = await new ChannelFactory(connection).CreateAsyncChannelAsync(subscription, timeout.Token);
            using var producer = new SnsMessageProducer(connection, new SnsPublication
            {
                Topic = new RoutingKey(topicName)
            });
            var message = new Message(new MessageHeader(Id.Random(), new RoutingKey(topicName), MessageType.MT_EVENT,
                traceState: new TraceState("orders=west"), baggage: Baggage.FromString("tenant=demo")),
                new MessageBody("order-42"));

            //Act
            await producer.SendAsync(message, timeout.Token);
            using var sqs = new AWSClientFactory(connection).CreateSqsClient();
            var queue = await sqs.GetQueueUrlAsync(queueName, timeout.Token);
            var result = await sqs.ReceiveMessageAsync(new Amazon.SQS.Model.ReceiveMessageRequest
            {
                QueueUrl = queue.QueueUrl, MessageAttributeNames = ["All"], WaitTimeSeconds = 10
            }, timeout.Token);
            var raw = await Assert.That(result.Messages).HasSingleItem();

            await Assert.That(raw.Body).IsEqualTo("order-42");
            await Assert.That(raw.MessageAttributes["id"].StringValue).IsEqualTo(message.Id.Value);
            using var headers = System.Text.Json.JsonDocument.Parse(raw.MessageAttributes["cloudeventheaders"].StringValue);
            await Assert.That(headers.RootElement.GetProperty("tracestate").GetString()).IsEqualTo("orders=west");
            await Assert.That(headers.RootElement.GetProperty("baggage").GetString()).IsEqualTo("tenant=demo");
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
