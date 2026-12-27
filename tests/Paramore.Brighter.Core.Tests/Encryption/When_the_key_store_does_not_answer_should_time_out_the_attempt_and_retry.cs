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
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Transforms.Transformers;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class HungKeyStoreTests
{
    [Test]
    public async Task When_the_key_store_does_not_answer_should_time_out_the_attempt_and_retry()
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var keyStore = new HangingOnceKeyStore(new InMemoryKeyStore());
        var clock = new DelaySkippingTimeProvider();
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays(clock);
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");
        var encrypted = await transformer.WrapAsync(CreateMessage(plaintext), new Publication());

        //Act - no token from the caller, as when the Proactor translates a message
        var unwrapping = transformer.UnwrapAsync(encrypted);
        await keyStore.WhenHungAsync();
        clock.Advance(TimeSpan.FromSeconds(5));
        var decrypted = await unwrapping.WaitAsync(TimeSpan.FromSeconds(5));

        //Assert
        await Assert.That(decrypted.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(2);
    }

    private static Message CreateMessage(byte[] plaintext) => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-hung-key-store"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(plaintext, new ContentType("application/json")));
}
