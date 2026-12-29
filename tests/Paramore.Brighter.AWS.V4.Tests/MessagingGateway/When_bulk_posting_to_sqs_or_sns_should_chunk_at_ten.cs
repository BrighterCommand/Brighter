#region Licence

/* The MIT License (MIT)
Copyright © 2026 Venkateshwar Reddy Vurumalla

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Amazon;
using Amazon.Runtime;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[Property("Category", "AWS")]
public class BulkPostBatchingTests
{
    private static AWSMessagingGatewayConnection Connection() =>
        new(new BasicAWSCredentials("test", "test"), RegionEndpoint.USEast1);

    private static Message[] Messages(int count, string topic = "orders") =>
        Enumerable.Range(0, count)
            .Select(i => new Message(
                new MessageHeader(Id.Random(), new RoutingKey(topic), MessageType.MT_EVENT),
                new MessageBody($"message {i}")))
            .ToArray();

    [Test]
    public async Task When_bulk_posting_to_sqs_should_chunk_at_the_aws_limit_of_ten()
    {
        using var producer = new SqsMessageProducer(Connection(),
            new SqsPublication(new ChannelName("https://sqs.us-east-1.amazonaws.com/123/orders"),
                findQueueBy: QueueFindBy.Url));

        var batches = (await producer.CreateBatchesAsync(Messages(25), CancellationToken.None)).ToList();

        await Assert.That(batches.Select(b => b.Ids().Count()))
            .IsEquivalentTo(new[] { 10, 10, 5 }, CollectionOrdering.Matching);
        foreach (var batch in batches)
            await Assert.That(batch.RoutingKey.Value).IsEqualTo("orders");
    }

    [Test]
    public async Task When_bulk_posting_to_sns_should_chunk_at_the_aws_limit_of_ten()
    {
        using var producer = new SnsMessageProducer(Connection(),
            new SnsPublication(topicArn: "arn:aws:sns:us-east-1:123:orders"));

        var batches = (await producer.CreateBatchesAsync(Messages(11), CancellationToken.None)).ToList();

        await Assert.That(batches.Select(b => b.Ids().Count()))
            .IsEquivalentTo(new[] { 10, 1 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_bulk_posting_no_messages_should_create_no_batches()
    {
        using var producer = new SqsMessageProducer(Connection(),
            new SqsPublication(new ChannelName("https://sqs.us-east-1.amazonaws.com/123/orders"),
                findQueueBy: QueueFindBy.Url));

        var batches = await producer.CreateBatchesAsync(Messages(0), CancellationToken.None);

        await Assert.That(batches).IsEmpty();
    }

    [Test]
    public async Task When_bulk_posting_multiple_topics_should_reject_the_batch()
    {
        using var producer = new SnsMessageProducer(Connection(),
            new SnsPublication(topicArn: "arn:aws:sns:us-east-1:123:orders"));
        var messages = Messages(1, "orders").Concat(Messages(1, "payments")).ToArray();

        await Assert.That(async () => await producer.CreateBatchesAsync(messages, CancellationToken.None))
            .ThrowsExactly<InvalidOperationException>();
    }
}
