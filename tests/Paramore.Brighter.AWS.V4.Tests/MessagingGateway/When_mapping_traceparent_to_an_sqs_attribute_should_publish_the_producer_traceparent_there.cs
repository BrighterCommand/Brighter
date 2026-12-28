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
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Amazon.SQS.Model;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.AWS.V4.Tests.Helpers;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[Property("Category", "AWS")]
public class SqsTraceParentAttributeMappingTests
{
    [Test]
    public async Task When_mapping_traceparent_to_an_sqs_attribute_should_publish_the_producer_traceparent_there()
    {
        //Arrange
        const string ATTRIBUTE_NAME = "legacy-traceparent";
        using var source = new ActivitySource(nameof(SqsTraceParentAttributeMappingTests));
        using var provider = Sdk.CreateTracerProviderBuilder().AddSource(source.Name).Build();
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Mapping-{Guid.NewGuid():N}");
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var queue = await sqs.CreateQueueAsync(queueName, timeout.Token);
            var publication = new SqsPublication(new ChannelName(queue.QueueUrl), findQueueBy: QueueFindBy.Url)
            {
                WireMapping = new WireMessageMapping()
                    .Map(WireField.ReplyTo, WireTarget.Bag("reply-address"))
                    .Map(WireField.TraceParent, WireTarget.Attribute(ATTRIBUTE_NAME))
            };
            using var span = source.StartActivity("publish", ActivityKind.Producer);
            await Assert.That(span).IsNotNull();
            using var producer = new SqsMessageProducer(connection, publication) { Span = span };
            var message = new Message(
                new MessageHeader(Id.Random(), new RoutingKey(queueName), MessageType.MT_EVENT),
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
            var received = await Assert.That(response.Messages).HasSingleItem();
            await Assert.That(received.MessageAttributes[ATTRIBUTE_NAME].StringValue).IsEqualTo(span.Id);
            using var cloudEvents = JsonDocument.Parse(received.MessageAttributes["cloudeventheaders"].StringValue);
            await Assert.That(cloudEvents.RootElement.TryGetProperty("traceparent", out _)).IsFalse();
            await Assert.That(cloudEvents.RootElement.GetProperty("id").GetString()).IsEqualTo(message.Id.Value);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
