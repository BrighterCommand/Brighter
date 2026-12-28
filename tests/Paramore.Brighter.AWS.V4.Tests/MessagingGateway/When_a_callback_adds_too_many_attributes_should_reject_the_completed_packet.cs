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

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[Property("Category", "AWS")]
public class CompletedAwsPacketBudgetTests
{
    [Test]
    [Arguments(true, true)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(false, false)]
    public async Task When_a_callback_adds_too_many_attributes_should_reject_the_completed_packet(bool sns, bool withRules)
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var resources = new AwsTestResourceReaper(connection);
        var name = $"Wire-Count-{Guid.NewGuid():N}";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            using var sqs = new AWSClientFactory(connection).CreateSqsClient();
            using var notifications = new AWSClientFactory(connection).CreateSnsClient();
            var mapping = withRules ? new WireMessageMapping().Map(WireField.Subject, WireTarget.Bag("subject")) : null;
            await using IAmAMessageProducerAsync producer = sns
                ? new SnsMessageProducer(connection, new SnsPublication(topicArn: (await notifications.CreateTopicAsync(resources.TrackTopic(name), timeout.Token)).TopicArn)
                {
                    WireMapping = mapping,
                    MapToWire = (_, packet) =>
                    {
                        for (var i = 0; packet.MessageAttributes.Count < 11; i++)
                            packet.MessageAttributes["custom-" + i] = new() { DataType = "String", StringValue = "value" };
                        return packet;
                    }
                })
                : new SqsMessageProducer(connection, new SqsPublication(new ChannelName((await sqs.CreateQueueAsync(resources.TrackQueue(name), timeout.Token)).QueueUrl), findQueueBy: QueueFindBy.Url)
                {
                    WireMapping = mapping,
                    MapToWire = (_, packet) =>
                    {
                        for (var i = 0; packet.MessageAttributes.Count < 11; i++)
                            packet.MessageAttributes["custom-" + i] = new() { DataType = "String", StringValue = "value" };
                        return packet;
                    }
                });
            var message = new Message(new MessageHeader(Id.Random(), new RoutingKey(name), MessageType.MT_EVENT), new MessageBody("order"));

            //Act
            var error = await Assert.That(() => producer.SendAsync(message, timeout.Token)).ThrowsExactly<WireMappingException>();

            //Assert
            await Assert.That(error.Message).Contains("11 attributes");
        }
        finally
        {
            await resources.ReapAsync();
        }
    }
}
