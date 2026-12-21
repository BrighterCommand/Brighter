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
using System.Collections.Generic;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public partial class AzureServiceBusWireMappingTests
{
    public enum MappingFailure
    {
        None,
        Exception,
        InvalidContentType
    }

    [Test]
    [Arguments(MappingFailure.None)]
    [Arguments(MappingFailure.Exception)]
    [Arguments(MappingFailure.InvalidContentType)]
    public async Task When_normalizing_a_foreign_message_should_preserve_broker_settlement_metadata(MappingFailure failure)
    {
        //Arrange
        var subscription = new AzureServiceBusSubscription(new SubscriptionName("reader"), new ChannelName("orders"),
            new RoutingKey("orders"), typeof(ASBTestEvent), messagePumpType: MessagePumpType.Proactor)
        {
            MapFromWire = wire =>
            {
                wire.ApplicationProperties["LockToken"] = "foreign token";
                wire.ApplicationProperties["SequenceNumber"] = -1L;
                wire.SessionId = "foreign session";
                if (failure == MappingFailure.Exception)
                    throw new FormatException("Unknown message format");
                if (failure == MappingFailure.InvalidContentType)
                    wire.ContentType = "invalid mime type";
                wire.Body = BinaryData.FromString((string)wire.ApplicationProperties["payload"]);
                return wire;
            }
        };
        var foreign = new BrokeredMessage
        {
            Id = Id.Random().Value, ContentType = "text/plain", CorrelationId = string.Empty,
            MessageBodyValue = [0, 255, 2], ApplicationProperties = new Dictionary<string, object> { ["payload"] = "order" },
            LockToken = Guid.NewGuid().ToString(), SequenceNumber = 17
        };

        //Act
        var message = new AzureServiceBusMessageCreator(subscription).MapToBrighterMessage(foreign);

        //Assert
        if (failure != MappingFailure.None)
        {
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
            await Assert.That(message.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
            await Assert.That(message.Body.Memory.Span.SequenceEqual(foreign.MessageBodyValue)).IsTrue();
        }
        else
            await Assert.That(message.Body.Value).IsEqualTo("order");
        await Assert.That(message.Id.Value).IsEqualTo(foreign.Id);
        await Assert.That(message.Header.Bag["LockToken"]).IsEqualTo(foreign.LockToken);
        await Assert.That(message.Header.Bag["SequenceNumber"]).IsEqualTo(foreign.SequenceNumber);
        await Assert.That(message.Header.Bag.ContainsKey("SessionId")).IsFalse();
    }
}
