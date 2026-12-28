#region Licence
/* The MIT License (MIT)
Copyright © 2026 Furkan Tasci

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
using System.Net.Mime;
using System.Text;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class FreshNonceTests
{
    [Test]
    public async Task When_two_identical_messages_are_encrypted_with_the_same_data_key_should_differ()
    {
        //Arrange
        var dataKey = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var keyStore = new FixedDataKeyStore(dataKey, Encoding.UTF8.GetBytes("wrapped-data-key"), "1");

        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");

        //Act
        var first = transformer.Wrap(CreateMessage(), new Publication());
        var second = transformer.Wrap(CreateMessage(), new Publication());

        //Assert
        await Assert.That(second.Body.Memory.ToArray()).IsNotEquivalentTo(first.Body.Memory.ToArray(), CollectionOrdering.Matching);
    }

    private static Message CreateMessage() => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-fresh-nonce"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}"), new ContentType("application/json")));
}
