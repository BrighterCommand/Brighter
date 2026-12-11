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

#nullable enable

using System;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RocketMQ;
using Paramore.Brighter.RocketMQ.Tests.TestDoubles;
using Xunit;

namespace Paramore.Brighter.RocketMQ.Tests.MessagingGateway;

[Trait("Category", "RocketMQ")]
public class RocketMqWireMappingFailureTests
{
    public enum MappingFailure
    {
        CallbackThrows,
        CallbackCancels,
        InvalidJsonBody
    }

    [Theory]
    [InlineData(MappingFailure.CallbackThrows)]
    [InlineData(MappingFailure.CallbackCancels)]
    [InlineData(MappingFailure.InvalidJsonBody)]
    public async Task When_a_wire_mapper_rejects_a_delivery_should_preserve_the_original_payload_and_receipt(MappingFailure failureMode)
    {
        //Arrange
        var provider = new RocketMqMessageGatewayProvider();
        var topic = new RoutingKey("orders");
        var tag = $"mapping{Guid.NewGuid():N}";
        var subscription = new RocketMqSubscription<MyCommand>(new SubscriptionName(tag), new ChannelName(tag), topic,
            consumerGroup: tag, messagePumpType: MessagePumpType.Proactor, filter: new Org.Apache.Rocketmq.FilterExpression(tag));
        var publication = provider.CreatePublication(topic);
        publication.Tag = tag;
        if (failureMode == MappingFailure.InvalidJsonBody)
            subscription.WireMapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("subject"));
        else
            subscription.MapFromWire = wire =>
            {
                wire.Body[0] = 0;
                throw failureMode == MappingFailure.CallbackCancels ? new OperationCanceledException() : new FormatException("Unrecognized envelope");
            };
        var sent = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, subject: "order-17"),
            new MessageBody("internal payload"));
        IAmAChannelAsync? channel = null;
        IAmAMessageProducerAsync? producer = null;
        try
        {
            channel = await provider.CreateChannelAsync(subscription);
            producer = await provider.CreateProducerAsync(publication);

            //Act
            await producer.SendAsync(sent);
            var received = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));

            //Assert
            Assert.Equal(sent.Id, received.Id);
#pragma warning disable CS0618 // MT_UNACCEPTABLE is the message pump control signal for an unreadable delivery.
            Assert.Equal(MessageType.MT_UNACCEPTABLE, received.Header.MessageType);
#pragma warning restore CS0618
            Assert.Equal(sent.Body.Value, received.Body.Value);
            Assert.IsType<Org.Apache.Rocketmq.MessageView>(received.Header.Bag["ReceiptHandle"]);
            await channel.AcknowledgeAsync(received);
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}
