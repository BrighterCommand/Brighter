#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Threading.Tasks;
using Azure.Core.Amqp;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public partial class AzureServiceBusWireMappingTests
{
    [Test]
    public async Task When_the_mapper_rejects_an_amqp_value_should_retain_its_native_encoding()
    {
        //Arrange
        var raw = new AmqpAnnotatedMessage(AmqpMessageBody.FromValue("legacy AMQP value"));
        var delivery = ServiceBusReceivedMessage.FromAmqpMessage(raw, new BinaryData(Guid.NewGuid().ToByteArray()));
        await using var client = new InMemoryServiceBusClient(delivery);
        var subscription = new AzureServiceBusSubscription<ASBTestCommand>(new SubscriptionName("reader"),
            new ChannelName("orders"), new RoutingKey("orders"), makeChannels: OnMissingChannel.Assume)
        {
            MapFromWire = _ => throw new FormatException("Unsupported value")
        };
        await using var consumer = new AzureServiceBusConsumerFactory(client).CreateAsync(subscription);

        //Act
        var failure = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(1))).HasSingleItem();

        //Assert
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
        await Assert.That(failure.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
        await Assert.That(failure.Header.Bag["LockToken"]).IsEqualTo(delivery.LockToken);
        var body = AmqpAnnotatedMessage.FromBytes(new BinaryData(failure.Body.Memory)).Body;
        await Assert.That(body.TryGetValue(out var value)).IsTrue();
        await Assert.That(value).IsEqualTo("legacy AMQP value");
    }
}
