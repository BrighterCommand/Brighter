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
using System.Net.Mime;
using System.Text;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class EmptyBodyAndMissingContentTypeTests
{
    private const string TEXT_PLAIN_UTF8 = "text/plain; charset=utf-8";

    private readonly InMemoryKeyStore _keyStore = new();
    private readonly ResiliencePipelineRegistry<string> _registry = DefaultResiliencePipelines.SkippingRetryDelays();

    [Test]
    public async Task When_a_message_with_an_empty_body_or_no_content_type_is_encrypted_should_round_trip()
    {
        //Arrange
        var emptyBodyMessage = CreateMessage(Array.Empty<byte>());
        var noContentTypeMessage = CreateMessage(Encoding.UTF8.GetBytes("Ada"));
        noContentTypeMessage.Header.ContentType = null!;

        using var encryptor = CreateEncryptor();
        using var decryptor = new EncryptPayloadTransformer(_keyStore, _keyStore, _registry);

        //Act
        var emptyBodyDecrypted = decryptor.Unwrap(encryptor.Wrap(emptyBodyMessage, new Publication()));
        var noContentTypeDecrypted = decryptor.Unwrap(encryptor.Wrap(noContentTypeMessage, new Publication()));

        //Assert
        await Assert.That(emptyBodyDecrypted.Body.Memory.ToArray()).IsEmpty();
        await Assert.That(noContentTypeDecrypted.Header.ContentType).IsEqualTo(new ContentType(TEXT_PLAIN_UTF8));
    }

    [Test]
    public async Task When_a_message_with_no_content_type_is_encrypted_should_record_text_plain()
    {
        //Arrange
        var noContentTypeMessage = CreateMessage(Encoding.UTF8.GetBytes("Ada"));
        noContentTypeMessage.Header.ContentType = null!;

        using var encryptor = CreateEncryptor();

        //Act
        var encrypted = encryptor.Wrap(noContentTypeMessage, new Publication());

        //Assert
        await Assert.That(encrypted.Header.Bag["encryption_original_content_type"]).IsEqualTo(TEXT_PLAIN_UTF8);
    }

    private EncryptPayloadTransformer CreateEncryptor()
    {
        var encryptor = new EncryptPayloadTransformer(_keyStore, _keyStore, _registry);
        encryptor.InitializeWrapFromAttributeParams("orders");
        return encryptor;
    }

    private static Message CreateMessage(byte[] body) => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-empty-body-or-no-content-type"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(body, new ContentType("application/json")));
}
