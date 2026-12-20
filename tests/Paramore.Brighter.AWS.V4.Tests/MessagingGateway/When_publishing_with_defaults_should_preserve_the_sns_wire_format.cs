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
using Xunit;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[Trait("Category", "AWS")]
public class DefaultSnsWireFormatTests
{
    [Fact]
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
            var raw = Assert.Single(result.Messages);

            Assert.Equal("order-42", raw.Body);
            Assert.Equal(message.Id.Value, raw.MessageAttributes["id"].StringValue);
            using var headers = System.Text.Json.JsonDocument.Parse(raw.MessageAttributes["cloudeventheaders"].StringValue);
            Assert.Equal("orders=west", headers.RootElement.GetProperty("tracestate").GetString());
            Assert.Equal("tenant=demo", headers.RootElement.GetProperty("baggage").GetString());
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
