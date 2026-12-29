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
public class DefaultSqsFailureReceiptTests
{
    [Test]
    public async Task When_an_unmapped_sqs_delivery_has_invalid_content_type_should_preserve_its_id_and_receipt()
    {
        //Arrange
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Failure-{Guid.NewGuid():N}");
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var queue = await sqs.CreateQueueAsync(queueName, timeout.Token);
            await sqs.SendMessageAsync(new Amazon.SQS.Model.SendMessageRequest
            {
                QueueUrl = queue.QueueUrl, MessageBody = "order",
                MessageAttributes = new() { ["id"] = new() { DataType = "String", StringValue = "order-42" },
                    ["content-type"] = new() { DataType = "String", StringValue = "broken/mime/type" } }
            }, timeout.Token);
            var subscription = new SqsSubscription<Command>(channelName: new ChannelName(queue.QueueUrl),
                channelType: ChannelType.PointToPoint, findQueueBy: QueueFindBy.Url,
                queueAttributes: new SqsAttributes(rawMessageDelivery: true), makeChannels: OnMissingChannel.Assume,
                messagePumpType: MessagePumpType.Proactor);
            await using var consumer = new SqsMessageConsumerFactory(connection).CreateAsync(subscription);

            //Act
            var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();

            //Assert
            await Assert.That(received.Id.Value).IsEqualTo("order-42");
#pragma warning disable CS0618
            await Assert.That(received.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
            await Assert.That(string.IsNullOrEmpty((string)received.Header.Bag["ReceiptHandle"])).IsFalse();
            await consumer.AcknowledgeAsync(received, timeout.Token);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
