#region Licence
/* The MIT License (MIT)
Copyright © 2026 Brighter Contributors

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
using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.AzureServiceBus.Tests.Fakes;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class WireMappedBodyTests
{
    private readonly FakeServiceBusSenderWrapper _sender = new();

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_mapping_a_binary_message_to_the_wire_should_apply_the_body_setting_before_the_callback(
        bool sendBinaryBodyAsBytes, bool bulk)
    {
        //Arrange
        byte[] body = [0x1f, 0x8b, 0x00, 0xff];
        byte[] bodySeenByCallback = null;
        var publication = new AzureServiceBusPublication
        {
            MakeChannels = OnMissingChannel.Assume,
            SendBinaryBodyAsBytes = sendBinaryBodyAsBytes,
            WireMapping = new WireMessageMapping().Map(WireField.CorrelationId, WireTarget.Attribute("partner-reference")),
            MapToWire = (_, wire) =>
            {
                bodySeenByCallback = wire.Body.ToArray();
                return wire;
            }
        };
        var message = CreateMessage(new MessageBody(body, characterEncoding: CharacterEncoding.Raw));

        //Act
        await SendAsync(publication, message, bulk);

        //Assert
        var expected = sendBinaryBodyAsBytes ? body : BinaryData.FromString(Convert.ToBase64String(body)).ToArray();
        var sent = await Assert.That(_sender.SentMessages).HasSingleItem();
        await Assert.That(bodySeenByCallback).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(sent.Body.ToArray()).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(sent.ApplicationProperties["partner-reference"]).IsEqualTo("order-17");
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_mapping_a_header_into_a_json_body_should_send_the_mapped_body(
        bool sendBinaryBodyAsBytes, bool bulk)
    {
        //Arrange
        var publication = new AzureServiceBusPublication
        {
            MakeChannels = OnMissingChannel.Assume,
            SendBinaryBodyAsBytes = sendBinaryBodyAsBytes,
            WireMapping = new WireMessageMapping().Map(WireField.CorrelationId, WireTarget.Body("reference"))
        };
        var message = CreateMessage(new MessageBody("""{"orderId":42}"""));

        //Act
        await SendAsync(publication, message, bulk);

        //Assert
        var sent = await Assert.That(_sender.SentMessages).HasSingleItem();
        await Assert.That(sent.Body.ToString()).IsEqualTo("""{"orderId":42,"reference":"order-17"}""");
    }

    private static Message CreateMessage(MessageBody body) => new(
        new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT, correlationId: new Id("order-17")),
        body);

    private async Task SendAsync(AzureServiceBusPublication publication, Message message, bool bulk)
    {
        using var producer = new AzureServiceBusTopicMessageProducer(new FakeAdministrationClient(),
            new FakeServiceBusSenderProvider(_sender), publication);
        if (bulk)
            await producer.SendAsync((await producer.CreateBatchesAsync([message], default)).Single(), default);
        else
            await producer.SendAsync(message);
    }
}
