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

public class AsyncEncryptedMessageRoundTripTests
{
    [Test]
    public async Task When_a_message_is_encrypted_then_decrypted_async_should_restore_the_original_body()
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var originalContentType = new ContentType("application/json");
        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("encryption-round-trip-async"), MessageType.MT_EVENT,
                contentType: new ContentType(originalContentType.ToString())),
            new MessageBody(plaintext, new ContentType(originalContentType.ToString())));

        var keyStore = new InMemoryKeyStore();
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var encryptor = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        encryptor.InitializeWrapFromAttributeParams("orders");
        using var decryptor = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        decryptor.InitializeUnwrapFromAttributeParams();

        //Act
        var encrypted = await encryptor.WrapAsync(message, new Publication());
        var encryptedBody = encrypted.Body.Memory.ToArray();
        var decrypted = await decryptor.UnwrapAsync(encrypted);

        //Assert
        await Assert.That(encryptedBody).IsNotEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(decrypted.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(decrypted.Header.ContentType).IsEqualTo(originalContentType);
    }
}
