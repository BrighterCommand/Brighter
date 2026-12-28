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
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class A256CbcHs512RoundTripTests
{
    [Test]
    public async Task When_a_message_is_encrypted_with_A256CBC_HS512_should_restore_the_original_body()
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var originalContentType = new ContentType("application/json");

        var keyStore = new InMemoryKeyStore();
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var encryptor = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        encryptor.InitializeWrapFromAttributeParams("orders", EncryptionAlgorithm.A256CBC_HS512);
        using var decryptor = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        decryptor.InitializeUnwrapFromAttributeParams();

        //Act
        var encrypted = encryptor.Wrap(CreateMessage(plaintext, originalContentType), new Publication());
        var algorithm = encrypted.Header.Bag["encryption_algorithm"];
        var encryptedBody = encrypted.Body.Memory.ToArray();
        var decrypted = decryptor.Unwrap(encrypted);

        var encryptedAsync = await encryptor.WrapAsync(CreateMessage(plaintext, originalContentType), new Publication());
        var algorithmAsync = encryptedAsync.Header.Bag["encryption_algorithm"];
        var encryptedBodyAsync = encryptedAsync.Body.Memory.ToArray();
        var decryptedAsync = await decryptor.UnwrapAsync(encryptedAsync);

        //Assert
        await Assert.That(algorithm).IsEqualTo("A256CBC-HS512");
        await Assert.That(encryptedBody).IsNotEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(decrypted.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(decrypted.Header.ContentType).IsEqualTo(originalContentType);

        await Assert.That(algorithmAsync).IsEqualTo("A256CBC-HS512");
        await Assert.That(encryptedBodyAsync).IsNotEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(decryptedAsync.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(decryptedAsync.Header.ContentType).IsEqualTo(originalContentType);
    }

    private static Message CreateMessage(byte[] plaintext, ContentType contentType) => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-a256cbc-hs512-round-trip"), MessageType.MT_EVENT,
            contentType: new ContentType(contentType.ToString())),
        new MessageBody(plaintext, new ContentType(contentType.ToString())));
}
