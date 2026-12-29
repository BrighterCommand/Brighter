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

public class MalformedEncryptionHeadersTests
{
    private readonly InMemoryKeyStore _keyStore = new();
    private readonly ResiliencePipelineRegistry<string> _registry = DefaultResiliencePipelines.SkippingRetryDelays();
    private readonly Message _encrypted;

    public MalformedEncryptionHeadersTests()
    {
        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("encryption-malformed-headers"), MessageType.MT_EVENT,
                contentType: new ContentType("application/json")),
            new MessageBody(Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}"), new ContentType("application/json")));

        using var encryptor = new EncryptPayloadTransformer(_keyStore, _keyStore, _registry);
        encryptor.InitializeWrapFromAttributeParams("orders");
        _encrypted = encryptor.Wrap(message, new Publication());
    }

    [Test]
    [Arguments("encryption_key_id")]
    [Arguments("encryption_key_version")]
    [Arguments("encryption_wrapped_key")]
    [Arguments("encryption_original_content_type")]
    public async Task When_an_encryption_header_is_missing_or_malformed_should_fail_to_decrypt(string missingHeader)
    {
        //Arrange
        _encrypted.Header.Bag.Remove(missingHeader);
        using var decryptor = new EncryptPayloadTransformer(_keyStore, _keyStore, _registry);

        //Act
        var exception = TestExceptionRecorder.Capture(() => decryptor.Unwrap(_encrypted));

        //Assert
        var invalidOperation = await Assert.That(exception).IsTypeOf<InvalidOperationException>();
        await Assert.That(invalidOperation.Message).Contains(missingHeader);
    }

    [Test]
    public async Task When_the_wrapped_key_is_not_base64_should_fail_to_decrypt()
    {
        //Arrange
        _encrypted.Header.Bag["encryption_wrapped_key"] = "not base64!";
        using var decryptor = new EncryptPayloadTransformer(_keyStore, _keyStore, _registry);

        //Act
        var exception = TestExceptionRecorder.Capture(() => decryptor.Unwrap(_encrypted));

        //Assert
        await Assert.That(exception).IsTypeOf<FormatException>();
    }
}
