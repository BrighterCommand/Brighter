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

using System.Net.Mime;
using System.Text;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class KeyRotationTests
{
    [Test]
    public async Task When_the_key_is_rotated_after_a_message_is_encrypted_should_still_decrypt_it()
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var keyStore = new InMemoryKeyStore();
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");

        var wrappedBeforeRotation = transformer.Wrap(CreateMessage(plaintext), new Publication());

        //Act
        keyStore.Rotate("orders");
        var wrappedAfterRotation = transformer.Wrap(CreateMessage(plaintext), new Publication());
        var versionAfterRotation = wrappedAfterRotation.Header.Bag["encryption_key_version"];
        var unwrappedBeforeRotation = transformer.Unwrap(wrappedBeforeRotation);
        var unwrappedAfterRotation = transformer.Unwrap(wrappedAfterRotation);

        //Assert
        await Assert.That(versionAfterRotation).IsEqualTo("2");
        await Assert.That(unwrappedBeforeRotation.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(unwrappedAfterRotation.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
    }

    private static Message CreateMessage(byte[] plaintext) => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-key-rotation"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(plaintext, new ContentType("application/json")));
}
