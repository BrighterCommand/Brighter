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
using System.Threading.Tasks;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class PlaintextPassThroughTests
{
    [Test]
    public async Task When_a_message_without_encryption_headers_is_decrypted_should_return_it_unchanged()
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var contentType = new ContentType("application/json");
        var keyStore = new CountingKeyStore(new InMemoryKeyStore());

        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeUnwrapFromAttributeParams();

        //Act
        var unwrapped = transformer.Unwrap(CreatePlaintextMessage(plaintext, contentType));
        var unwrappedAsync = await transformer.UnwrapAsync(CreatePlaintextMessage(plaintext, contentType));

        //Assert
        await Assert.That(unwrapped.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(unwrapped.Header.ContentType).IsEqualTo(contentType);
        await Assert.That(unwrappedAsync.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(unwrappedAsync.Header.ContentType).IsEqualTo(contentType);
        await Assert.That(keyStore.GeneratedKeySizes).IsEmpty();
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(0);
    }

    private static Message CreatePlaintextMessage(byte[] plaintext, ContentType contentType) => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-pass-through"), MessageType.MT_EVENT,
            contentType: new ContentType(contentType.ToString())),
        new MessageBody(plaintext, new ContentType(contentType.ToString())));
}
