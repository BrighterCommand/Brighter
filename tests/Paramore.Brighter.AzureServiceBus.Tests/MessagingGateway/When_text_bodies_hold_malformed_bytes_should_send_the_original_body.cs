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

using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.AzureServiceBus.Tests.Fakes;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class MalformedTextBodyTests
{
    [Test]
    [Arguments(CharacterEncoding.UTF8, false, false)]
    [Arguments(CharacterEncoding.UTF8, false, true)]
    [Arguments(CharacterEncoding.UTF8, true, false)]
    [Arguments(CharacterEncoding.UTF8, true, true)]
    [Arguments(CharacterEncoding.ASCII, false, false)]
    [Arguments(CharacterEncoding.ASCII, false, true)]
    [Arguments(CharacterEncoding.ASCII, true, false)]
    [Arguments(CharacterEncoding.ASCII, true, true)]
    public async Task When_text_bodies_hold_malformed_bytes_should_send_the_original_body(
        CharacterEncoding characterEncoding, bool sendBinaryBodyAsBytes, bool bulk)
    {
        //Arrange
        byte[] body = [(byte)'o', (byte)'k', 0xff];
        var publication = new AzureServiceBusPublication
        {
            MakeChannels = OnMissingChannel.Assume,
            SendBinaryBodyAsBytes = sendBinaryBodyAsBytes
        };
        var sender = new FakeServiceBusSenderWrapper();
        using var producer = new AzureServiceBusTopicMessageProducer(new FakeAdministrationClient(),
            new FakeServiceBusSenderProvider(sender), publication);
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody(body, characterEncoding: characterEncoding));

        //Act
        if (bulk)
            await producer.SendAsync((await producer.CreateBatchesAsync([message], default)).Single(), default);
        else
            await producer.SendAsync(message);

        //Assert
        var sent = await Assert.That(sender.SentMessages).HasSingleItem();
        await Assert.That(sent.Body.ToArray()).IsEquivalentTo(body, CollectionOrdering.Matching);
    }
}
