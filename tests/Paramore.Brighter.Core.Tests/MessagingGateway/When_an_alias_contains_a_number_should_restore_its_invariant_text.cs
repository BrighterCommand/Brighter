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

public class NumericWireAliasTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_an_alias_contains_a_number_should_restore_its_invariant_text(bool body)
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.CorrelationId, body ? WireTarget.Body("reference") : WireTarget.Bag("reference"));
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("""{"reference":42.5}"""));
        message.Header.Bag["reference"] = 42.5m;

        //Act
        var restored = mapping.Read(message);

        //Assert
        await Assert.That(restored.Header.CorrelationId.Value).IsEqualTo("42.5");
    }
}
