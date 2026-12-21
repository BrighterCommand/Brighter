#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using System.Threading.Tasks;
using ServiceStack.Redis;
using Paramore.Brighter.MessagingGateway.Redis;

namespace Paramore.Brighter.Redis.Tests.MessagingGateway;

[NotInParallel("Redis Shared Pool")]
public class DefaultRedisRetryStorageTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_an_unmapped_retry_cannot_be_indexed_should_already_have_stored_the_updated_payload(bool asynchronous)
    {
        var gateway = new RedisMessageGatewayProvider();
        var topic = gateway.GetOrCreateRoutingKey();
        var queue = gateway.GetOrCreateChannelName();
        var config = RedisFixture.RedisMessagingGatewayConfiguration();
        using var consumer = new RedisMessageConsumer(config, queue, topic);
        using var producer = new RedisMessageProducer(config, gateway.CreatePublication(topic));
        using var redis = new RedisClient(config.RedisConnectionString);
        var message = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("original"));
        consumer.Receive(TimeSpan.FromMilliseconds(50));
        producer.Send(message);
        var key = topic.Value + "." + await Assert.That(redis.GetAllItemsFromList(queue.Value)).HasSingleItem();
        try
        {
            var received = await Assert.That(consumer.Receive(TimeSpan.FromSeconds(3))).HasSingleItem();
            await Assert.That(received.Id).IsEqualTo(message.Id);
            received.Body = new MessageBody("updated");
            // A scalar at the index makes RPUSH fail while the message store remains writable.
            redis.SetValue(queue.Value, "occupied");
            if (asynchronous)
                await Assert.That(() => consumer.RequeueAsync(received)).ThrowsExactly<RedisResponseException>();
            else
                await Assert.That(() => consumer.Requeue(received)).ThrowsExactly<RedisResponseException>();

            var wire = redis.GetValue(key);
            await Assert.That(wire).StartsWith("<HEADER ");
            await Assert.That(wire).Contains("<BODY" + Environment.NewLine + "updated" + Environment.NewLine + "BODY/>");
            await Assert.That(RedisMessageCreator.CreateMessage(wire).Id).IsEqualTo(message.Id);
        }
        finally
        {
            redis.Remove(queue.Value);
            redis.Remove(key);
            consumer.Purge();
        }
    }
}
