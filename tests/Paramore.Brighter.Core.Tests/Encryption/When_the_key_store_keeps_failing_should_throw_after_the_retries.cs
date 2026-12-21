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
using System.Threading.Tasks;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class ExhaustedKeyStoreRetriesTests
{
    [Test]
    public async Task When_the_key_store_keeps_failing_should_throw_after_the_retries()
    {
        //Arrange
        var keyStore = new ThrowingUnwrapKeyStore(new InMemoryKeyStore(), () => new TimeoutException("The key store timed out"));
        using var registry = new ResiliencePipelineRegistry<string>().AddBrighterDefault();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");
        var encrypted = transformer.Wrap(CreateMessage(), new Publication());

        //Act
        var exception = TestExceptionRecorder.Capture(() => transformer.Unwrap(encrypted));

        //Assert
        await Assert.That(exception).IsTypeOf<TimeoutException>();
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(4);
    }

    [Test]
    public async Task When_the_key_store_times_out_with_a_canceled_task_should_retry()
    {
        //Arrange - HttpClient reports a timeout as a TaskCanceledException, with no cancellation from the caller
        var keyStore = new ThrowingUnwrapKeyStore(new InMemoryKeyStore(), () => new TaskCanceledException("The request timed out"));
        using var registry = new ResiliencePipelineRegistry<string>().AddBrighterDefault();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");
        var encrypted = transformer.Wrap(CreateMessage(), new Publication());

        //Act
        var exception = TestExceptionRecorder.Capture(() => transformer.Unwrap(encrypted));

        //Assert
        await Assert.That(exception).IsTypeOf<TaskCanceledException>();
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(4);
    }

    private static Message CreateMessage() => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-exhausted-retries"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}"), new ContentType("application/json")));
}
