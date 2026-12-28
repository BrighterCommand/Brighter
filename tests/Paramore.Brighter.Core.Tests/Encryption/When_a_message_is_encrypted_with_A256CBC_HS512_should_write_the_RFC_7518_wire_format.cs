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

public class A256CbcHs512WireFormatTests
{
    private const int IV_SIZE = 16;
    private const int TAG_SIZE = 32;
    private const int HALF_KEY_SIZE = 32;

    [Test]
    public async Task When_a_message_is_encrypted_with_A256CBC_HS512_should_write_the_RFC_7518_wire_format()
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var dataKey = Enumerable.Range(1, 64).Select(i => (byte)i).ToArray();
        var keyStore = new FixedDataKeyStore(dataKey, Encoding.UTF8.GetBytes("wrapped-data-key"), "7");

        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("encryption-a256cbc-hs512-wire-format"), MessageType.MT_EVENT,
                contentType: new ContentType("application/json")),
            new MessageBody(plaintext, new ContentType("application/json")));

        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders", EncryptionAlgorithm.A256CBC_HS512);

        //Act
        var body = transformer.Wrap(message, new Publication()).Body.Memory.ToArray();

        //Assert
        var iv = body.Take(IV_SIZE).ToArray();
        var ciphertext = body.Skip(IV_SIZE).Take(body.Length - IV_SIZE - TAG_SIZE).ToArray();
        var tag = body.Skip(body.Length - TAG_SIZE).ToArray();
        var macKey = dataKey.Take(HALF_KEY_SIZE).ToArray();
        var encryptionKey = dataKey.Skip(HALF_KEY_SIZE).ToArray();
        var additionalData = AdditionalData("A256CBC-HS512", "orders", "7");

        await Assert.That(tag).IsEquivalentTo(Tag(macKey, additionalData, iv, ciphertext), CollectionOrdering.Matching);
        await Assert.That(DecryptWithAesCbc(encryptionKey, iv, ciphertext)).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
    }

    private static byte[] Tag(byte[] macKey, byte[] additionalData, byte[] iv, byte[] ciphertext)
    {
        var additionalDataLengthInBits = (ulong)additionalData.Length * 8;
        var al = Enumerable.Range(0, 8).Select(i => (byte)(additionalDataLengthInBits >> (56 - 8 * i))).ToArray();

        using var hmac = new HMACSHA512(macKey);
        var mac = hmac.ComputeHash(additionalData.Concat(iv).Concat(ciphertext).Concat(al).ToArray());
        return mac.Take(TAG_SIZE).ToArray();
    }

    private static byte[] DecryptWithAesCbc(byte[] key, byte[] iv, byte[] ciphertext)
    {
        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = key;
        aes.IV = iv;
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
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
