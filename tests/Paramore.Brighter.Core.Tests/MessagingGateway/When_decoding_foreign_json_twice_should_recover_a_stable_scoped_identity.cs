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


namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class ForeignJsonDeliveryIdentityTests
{
    [Test]
    public async Task When_decoding_foreign_json_twice_should_recover_a_stable_scoped_identity()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("subject"));
        var topic = new RoutingKey("orders");
        const string PACKET = """{"subject":"invoice","partnerId":"order-42"}""";

        //Act
        var first = JsonWireMessage.Read(PACKET, topic, mapping);
        var retry = JsonWireMessage.Read(PACKET, topic, mapping);

        //Assert
        await Assert.That(retry.Id).IsEqualTo(first.Id);
        var firstRow = new Id("orders/17");
        var secondRow = new Id("orders/18");
        await Assert.That(JsonWireMessage.Read(PACKET, topic, mapping, null, firstRow).Id).IsEqualTo(firstRow);
        await Assert.That(JsonWireMessage.Read(PACKET, topic, mapping, null, secondRow).Id).IsEqualTo(secondRow);
        await Assert.That(JsonWireMessage.Failure(topic, new MessageBody(PACKET), firstRow).Id).IsEqualTo(firstRow);
        var partner = mapping.Map(WireField.MessageId, WireTarget.Body("partnerId"));
        await Assert.That(JsonWireMessage.Read(PACKET, topic, partner, null, firstRow).Id.Value).IsEqualTo("order-42");
        await Assert.That(JsonWireMessage.Read(PACKET, new RoutingKey("returns"), mapping).Id).IsNotEqualTo(first.Id);
        await Assert.That(JsonWireMessage.Read("""{"subject":"refund"}""", topic, mapping).Id).IsNotEqualTo(first.Id);
    }
}
