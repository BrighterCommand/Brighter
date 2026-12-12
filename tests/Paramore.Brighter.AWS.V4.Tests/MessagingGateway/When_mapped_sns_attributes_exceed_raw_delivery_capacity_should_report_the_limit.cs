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
public class SnsWireAttributeCapacityTests
{
    [Fact]
    public async Task When_mapped_sns_attributes_exceed_raw_delivery_capacity_should_report_the_limit()
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var topic = reaper.TrackTopic($"Attribute-Limit-{Guid.NewGuid():N}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            using var sns = new AWSClientFactory(connection).CreateSnsClient();
            var arn = (await sns.CreateTopicAsync(topic, timeout.Token)).TopicArn;
            using var producer = new SnsMessageProducer(connection, new SnsPublication(topicArn: arn)
            {
                WireMapping = new WireMessageMapping()
                    .Map(WireField.TraceParent, WireTarget.Attribute("parent"))
                    .Map(WireField.TraceState, WireTarget.Attribute("state"))
                    .Map(WireField.Baggage, WireTarget.Attribute("context"))
            });
            var message = new Message(new MessageHeader(Id.Random(), new RoutingKey(topic), MessageType.MT_EVENT,
                correlationId: Id.Random(), replyTo: new RoutingKey("reply"),
                traceParent: "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
                traceState: "orders=west", baggage: Baggage.FromString("tenant=demo")), new MessageBody("order"));

            //Act
            var failure = await Assert.ThrowsAsync<ConfigurationException>(() => producer.SendAsync(message, timeout.Token));

            //Assert
            Assert.Contains("ten", failure.Message);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
