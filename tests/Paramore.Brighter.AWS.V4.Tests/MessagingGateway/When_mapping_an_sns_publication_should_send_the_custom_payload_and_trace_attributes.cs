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
public class SnsWireMappingTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_mapping_an_sns_publication_should_send_the_custom_payload_and_trace_attributes(bool raw)
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Reader-{Guid.NewGuid():N}");
        var topicName = reaper.TrackTopic($"Wire-Writer-{Guid.NewGuid():N}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var mapping = new WireMessageMapping()
            .Map(WireField.ReplyTo, WireTarget.Bag("reply-address"))
            .Map(WireField.TraceState, WireTarget.Attribute("legacy-state"))
            .Map(WireField.Baggage, WireTarget.Attribute("legacy-bag"));
        var subscription = new SqsSubscription(new SubscriptionName(queueName), new ChannelName(queueName),
            ChannelType.PubSub, new RoutingKey(topicName), requestType: typeof(Command),
            messagePumpType: MessagePumpType.Proactor, queueAttributes: new SqsAttributes(rawMessageDelivery: raw))
        {
            WireMapping = mapping
        };
        try
        {
            await using var channel = await new ChannelFactory(connection).CreateAsyncChannelAsync(subscription, timeout.Token);
            using var producer = new SnsMessageProducer(connection, new SnsPublication
            {
                Topic = new RoutingKey(topicName), WireMapping = mapping,
                MapToWire = (brighter, request) =>
                {
                    request.Message = request.MessageAttributes["legacy-state"].StringValue + "/" +
                        request.MessageAttributes["legacy-bag"].StringValue + "/" + brighter.Body.Value;
                    return request;
                }
            });
            var message = new Message(new MessageHeader(Id.Random(), new RoutingKey(topicName), MessageType.MT_EVENT,
                traceState: new TraceState("orders=west"), baggage: Baggage.FromString("tenant=demo")),
                new MessageBody("order-42"));

            //Act
            await producer.SendAsync(message, timeout.Token);
            var result = await channel.ReceiveAsync(TimeSpan.FromSeconds(10), timeout.Token);

            //Assert
            await Assert.That(result.Body.Value).IsEqualTo("orders=west/tenant=demo/order-42");
            await Assert.That(result.Header.TraceState?.Value).IsEqualTo("orders=west");
            await Assert.That(result.Header.Baggage.ToString()).IsEqualTo("tenant=demo");
            await channel.AcknowledgeAsync(result, timeout.Token);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
