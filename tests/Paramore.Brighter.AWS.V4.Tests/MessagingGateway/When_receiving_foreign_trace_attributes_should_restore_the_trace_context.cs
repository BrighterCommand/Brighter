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
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Amazon.SQS.Model;
using Paramore.Brighter.AWS.V4.Tests.Helpers;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[Property("Category", "AWS")]
public class SqsForeignTraceContextTests
{
    [Test]
    [Arguments(true, true)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(false, false)]
    public async Task When_receiving_foreign_trace_attributes_should_restore_the_trace_context(bool rawDelivery, bool foreignFieldsPresent)
    {
        //Arrange
        const string TRACE_PARENT = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        const string TRACE_STATE = "orders=west";
        const string BAGGAGE = "tenant=demo";
        const string BODY = "order placed";
        var attributes = new Dictionary<string, string>
        {
            ["legacy-parent"] = TRACE_PARENT,
            ["legacy-state"] = TRACE_STATE,
            ["legacy-baggage"] = BAGGAGE,
            ["order-region"] = "west"
        };
        if (!foreignFieldsPresent)
        {
            attributes.Remove("legacy-parent");
            attributes.Remove("legacy-state");
            attributes.Remove("legacy-baggage");
            attributes["cloudeventheaders"] = JsonSerializer.Serialize(new
            {
                traceparent = TRACE_PARENT, tracestate = TRACE_STATE, baggage = BAGGAGE
            });
        }
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Foreign-Trace-{Guid.NewGuid():N}");
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var queue = await sqs.CreateQueueAsync(queueName, timeout.Token);
            var request = new SendMessageRequest { QueueUrl = queue.QueueUrl, MessageBody = BODY };
            if (rawDelivery)
            {
                request.MessageAttributes = attributes.ToDictionary(pair => pair.Key,
                    pair => new MessageAttributeValue { DataType = "String", StringValue = pair.Value });
            }
            else
            {
                request.MessageBody = JsonSerializer.Serialize(new
                {
                    Type = "Notification",
                    Message = BODY,
                    MessageAttributes = attributes.ToDictionary(pair => pair.Key,
                        pair => new { Type = "String", Value = pair.Value })
                });
            }
            await sqs.SendMessageAsync(request, timeout.Token);
            var subscription = new SqsSubscription(new SubscriptionName(queueName), new ChannelName(queue.QueueUrl),
                ChannelType.PointToPoint, new RoutingKey(queueName), requestType: typeof(Command),
                messagePumpType: MessagePumpType.Proactor, findQueueBy: QueueFindBy.Url,
                queueAttributes: new SqsAttributes(rawMessageDelivery: rawDelivery),
                makeChannels: OnMissingChannel.Assume)
            {
                WireMapping = new WireMessageMapping()
                    .Map(WireField.TraceParent, WireTarget.Attribute("legacy-parent"))
                    .Map(WireField.TraceState, WireTarget.Attribute("legacy-state"))
                    .Map(WireField.Baggage, WireTarget.Attribute("legacy-baggage"))
            };
            await using var consumer = new SqsMessageConsumerFactory(connection).CreateAsync(subscription);

            //Act
            var message = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(10), timeout.Token)).HasSingleItem();

            //Assert
            await Assert.That(message.Header.TraceParent?.Value).IsEqualTo(TRACE_PARENT);
            await Assert.That(message.Header.TraceState?.Value).IsEqualTo(TRACE_STATE);
            await Assert.That(message.Header.Baggage.ToString()).IsEqualTo(BAGGAGE);
            await Assert.That(message.Body.Value).IsEqualTo(BODY);
            await Assert.That(message.Header.Bag["order-region"]).IsEqualTo("west");
            await Assert.That(message.Header.Bag.Keys).DoesNotContain("legacy-parent");
            await Assert.That(string.IsNullOrEmpty(await Assert.That(message.Header.Bag["ReceiptHandle"]).IsTypeOf<string>())).IsFalse();
            await consumer.AcknowledgeAsync(message, timeout.Token);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
