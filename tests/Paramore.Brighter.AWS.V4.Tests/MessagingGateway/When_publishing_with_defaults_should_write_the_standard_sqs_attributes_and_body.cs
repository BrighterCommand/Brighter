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
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Amazon.SQS.Model;
using Paramore.Brighter.AWS.V4.Tests.Helpers;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Xunit;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[Trait("Category", "AWS")]
public class DefaultSqsPacketTests
{
    [Fact]
    public async Task When_publishing_with_defaults_should_write_the_standard_sqs_attributes_and_body()
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Mapping-{Guid.NewGuid():N}");
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var queue = await sqs.CreateQueueAsync(queueName, timeout.Token);
            var publication = new SqsPublication(new ChannelName(queue.QueueUrl), findQueueBy: QueueFindBy.Url);
            using var producer = new SqsMessageProducer(connection, publication);
            var message = new Message(
                new MessageHeader(Id.Random(), new RoutingKey(queueName), MessageType.MT_EVENT, correlationId: "order-42", subject: "invoice", replyTo: new RoutingKey("reply")),
                new MessageBody("order placed"));

            //Act
            await producer.SendAsync(message, timeout.Token);
            var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = queue.QueueUrl,
                MessageAttributeNames = ["All"],
                WaitTimeSeconds = 10
            }, timeout.Token);

            //Assert
            var received = Assert.Single(response.Messages);
            Assert.Equal("order placed", received.Body);
            Assert.Equal(new[] { "bag", "cloudeventheaders", "content-type", "correlation-id", "id", "message-type",
                "reply-to", "subject", "timestamp", "topic" }, received.MessageAttributes.Keys.OrderBy(key => key, StringComparer.Ordinal));
            Assert.Equal("order-42", received.MessageAttributes["correlation-id"].StringValue);
            Assert.Equal("invoice", received.MessageAttributes["subject"].StringValue);
            using var cloudEvents = JsonDocument.Parse(received.MessageAttributes["cloudeventheaders"].StringValue);
            Assert.Equal(message.Id.Value, cloudEvents.RootElement.GetProperty("id").GetString());
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
