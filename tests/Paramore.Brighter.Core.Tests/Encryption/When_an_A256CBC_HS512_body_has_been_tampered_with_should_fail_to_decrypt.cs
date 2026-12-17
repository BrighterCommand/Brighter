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
using System.Security.Cryptography;
using System.Text;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class A256CbcHs512TamperedBodyTests
{
    private const int IV_SIZE = 16;
    private const int FIRST_IV_BYTE = 0;
    private const int FIRST_CIPHERTEXT_BLOCK_BYTE = IV_SIZE;

    [Theory]
    [InlineData(FIRST_IV_BYTE)]
    [InlineData(FIRST_CIPHERTEXT_BLOCK_BYTE)]
    public void When_an_A256CBC_HS512_body_has_been_tampered_with_should_fail_to_decrypt(int tamperedByte)
    {
        //Arrange
        var threeBlockPlaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\",\"email\":\"ada@example.com\"}");
        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("encryption-a256cbc-hs512-tampered-body"), MessageType.MT_EVENT,
                contentType: new ContentType("application/json")),
            new MessageBody(threeBlockPlaintext, new ContentType("application/json")));

        var keyStore = new InMemoryKeyStore();
        using var registry = BrighterDefaultRegistry.On(new DelaySkippingTimeProvider());
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders", EncryptionAlgorithm.A256CBC_HS512);

        var encrypted = transformer.Wrap(message, new Publication());
        var tamperedBody = encrypted.Body.Memory.ToArray();
        tamperedBody[tamperedByte] ^= 0x01;
        encrypted.Body = new MessageBody(tamperedBody, encrypted.Body.ContentType, CharacterEncoding.Raw);

        //Act
        var exception = Record.Exception(() => transformer.Unwrap(encrypted));

        //Assert
        Assert.IsAssignableFrom<CryptographicException>(exception);
    }
}
