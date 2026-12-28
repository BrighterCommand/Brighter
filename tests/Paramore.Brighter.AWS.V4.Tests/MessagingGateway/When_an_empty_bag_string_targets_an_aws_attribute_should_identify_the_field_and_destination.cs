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
public class AwsEmptyWireAttributeTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_an_empty_bag_string_targets_an_aws_attribute_should_identify_the_field_and_destination(bool useSns)
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var resources = new AwsTestResourceReaper(connection);
        var name = $"Empty-Attribute-{Guid.NewGuid():N}";
        var mapping = new WireMessageMapping().Map(WireField.ReplyTo, WireTarget.Bag("reply-address"))
            .Map(WireField.Bag("order-code"), WireTarget.Attribute("partner-id"));
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey(name), MessageType.MT_EVENT), new MessageBody("order"));
        message.Header.Bag["order-code"] = "";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            using var sns = new AWSClientFactory(connection).CreateSnsClient();
            using var sqs = new AWSClientFactory(connection).CreateSqsClient();
            await using IAmAMessageProducerAsync producer = useSns
                ? new SnsMessageProducer(connection, new SnsPublication(topicArn:
                    (await sns.CreateTopicAsync(resources.TrackTopic(name), timeout.Token)).TopicArn) { WireMapping = mapping })
                : new SqsMessageProducer(connection, new SqsPublication(new ChannelName(
                    (await sqs.CreateQueueAsync(resources.TrackQueue(name), timeout.Token)).QueueUrl), findQueueBy: QueueFindBy.Url)
                    { WireMapping = mapping });

            //Act
            var error = await Assert.That(() => producer.SendAsync(message, timeout.Token)).ThrowsExactly<WireMappingException>();

            //Assert
            await Assert.That(error.Message).Contains("order-code");
            await Assert.That(error.Message).Contains("partner-id");
            await Assert.That(error.Message).Contains("empty", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await resources.ReapAsync();
        }
    }
}
