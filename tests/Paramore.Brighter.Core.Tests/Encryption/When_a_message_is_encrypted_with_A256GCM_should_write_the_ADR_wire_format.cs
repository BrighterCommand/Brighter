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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class A256GcmWireFormatTests
{
    private const int NONCE_SIZE = 12;
    private const int TAG_SIZE = 16;

    [Test]
    public async Task When_a_message_is_encrypted_with_A256GCM_should_write_the_ADR_wire_format()
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var dataKey = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var wrappedKey = Encoding.UTF8.GetBytes("wrapped-data-key");
        var keyStore = new FixedDataKeyStore(dataKey, wrappedKey, "7");

        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("encryption-wire-format"), MessageType.MT_EVENT,
                contentType: new ContentType("application/json")),
            new MessageBody(plaintext, new ContentType("application/json")));

        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");

        //Act
        var encrypted = transformer.Wrap(message, new Publication());
        var bag = new Dictionary<string, object>(encrypted.Header.Bag);
        var contentType = encrypted.Header.ContentType;
        var body = encrypted.Body.Memory.ToArray();
        var decrypted = transformer.Unwrap(encrypted);

        //Assert
        await Assert.That(bag["encryption_algorithm"]).IsEqualTo("A256GCM");
        await Assert.That(bag["encryption_key_id"]).IsEqualTo("orders");
        await Assert.That(bag["encryption_key_version"]).IsEqualTo("7");
        await Assert.That(bag["encryption_wrapped_key"]).IsEqualTo(Convert.ToBase64String(wrappedKey));
        await Assert.That(bag["encryption_original_content_type"]).IsEqualTo("application/json");
        await Assert.That(contentType).IsEqualTo(new ContentType("application/octet-stream"));

        await Assert.That(DecryptWithAesGcm(dataKey, body, AdditionalData("A256GCM", "orders", "7"))).IsEquivalentTo(plaintext, CollectionOrdering.Matching);

        await Assert.That(decrypted.Header.Bag.Keys).DoesNotContain("encryption_algorithm");
        await Assert.That(decrypted.Header.Bag.Keys).DoesNotContain("encryption_key_id");
        await Assert.That(decrypted.Header.Bag.Keys).DoesNotContain("encryption_key_version");
        await Assert.That(decrypted.Header.Bag.Keys).DoesNotContain("encryption_wrapped_key");
        await Assert.That(decrypted.Header.Bag.Keys).DoesNotContain("encryption_original_content_type");
    }

    private static byte[] DecryptWithAesGcm(byte[] key, byte[] body, byte[] additionalData)
    {
        var ciphertextLength = body.Length - NONCE_SIZE - TAG_SIZE;
        var nonce = body.AsSpan(0, NONCE_SIZE);
        var ciphertext = body.AsSpan(NONCE_SIZE, ciphertextLength);
        var tag = body.AsSpan(NONCE_SIZE + ciphertextLength, TAG_SIZE);
        var plaintext = new byte[ciphertextLength];

        using var aesGcm = new AesGcm(key, TAG_SIZE);
        aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, additionalData);
        return plaintext;
    }

    private static byte[] AdditionalData(params string[] values)
    {
        var additionalData = new List<byte>();
        foreach (var value in values)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            var length = bytes.Length;
            additionalData.AddRange(new[] { (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length });
            additionalData.AddRange(bytes);
        }
        return additionalData.ToArray();
    }
}
