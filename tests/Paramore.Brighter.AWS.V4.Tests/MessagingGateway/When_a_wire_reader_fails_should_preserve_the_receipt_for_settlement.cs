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
public class SqsWireReaderFailureTests
{
    [Test]
    [Arguments(true, true)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(false, false)]
    public async Task When_a_wire_reader_fails_should_preserve_the_receipt_for_settlement(bool raw, bool throwInMapper)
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
            var sent = await sqs.SendMessageAsync(queue.QueueUrl, "invalid payload", timeout.Token);
            var subscription = new SqsSubscription<Command>(channelName: new ChannelName(queue.QueueUrl),
                channelType: ChannelType.PointToPoint, findQueueBy: QueueFindBy.Url,
                queueAttributes: new SqsAttributes(rawMessageDelivery: raw), makeChannels: OnMissingChannel.Assume,
                messagePumpType: MessagePumpType.Proactor)
            {
                WireMapping = new WireMessageMapping().Map(WireField.CorrelationId, WireTarget.Body("order-reference")),
                MapFromWire = delivery =>
                {
                    if (throwInMapper)
                        throw new FormatException("Malformed foreign envelope.");

                    delivery.Body = "mutated";
                    delivery.ReceiptHandle = "wrong-handle";
                    return new Message(new MessageHeader(new Id("foreign-id"), new RoutingKey(queueName), MessageType.MT_EVENT),
                        new MessageBody("malformed JSON"));
                }
            };
            await using var consumer = new SqsMessageConsumerFactory(connection).CreateAsync(subscription);

            //Act
            var failed = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();

            //Assert
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
            await Assert.That(failed.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
            await Assert.That(failed.Id.Value).IsEqualTo(sent.MessageId);
            await Assert.That(failed.Body.Value).IsEqualTo("invalid payload");
            await Assert.That(string.IsNullOrEmpty(await Assert.That(failed.Header.Bag["ReceiptHandle"]).IsTypeOf<string>())).IsFalse();
            await consumer.AcknowledgeAsync(failed, timeout.Token);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
