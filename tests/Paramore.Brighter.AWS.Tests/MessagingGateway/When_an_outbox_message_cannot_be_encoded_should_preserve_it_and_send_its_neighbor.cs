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

#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Amazon.SQS.Model;
using Paramore.Brighter.AWS.Tests.Helpers;
using Paramore.Brighter.AWS.Tests.TestDoubles;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.MessagingGateway.AWSSQS;
using Polly.Registry;

namespace Paramore.Brighter.AWS.Tests.MessagingGateway;

[Property("Category", "AWS")]
public class UnencodableOutboxMessageTests
{
    [Test]
    public async Task When_an_outbox_message_cannot_be_encoded_should_preserve_it_and_send_its_neighbor()
    {
        //Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var name = reaper.TrackQueue($"Outbox-Encoding-{Guid.NewGuid():N}");
        var topic = new RoutingKey(name);
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        try
        {
            var queue = await sqs.CreateQueueAsync(name, timeout.Token);
            var publication = new SqsPublication(new ChannelName(queue.QueueUrl), findQueueBy: QueueFindBy.Url)
            {
                Topic = topic,
                WireMapping = new WireMessageMapping().Map(WireField.MessageId, WireTarget.Body("id"))
            };
            using var registry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
            {
                [new ProducerKey(topic, publication.Type)] = new SqsMessageProducer(connection, publication)
            });
            var outbox = new InMemoryOutbox(TimeProvider.System);
            var breaker = new InMemoryOutboxCircuitBreaker();
            var context = new RequestContext();
            var mappers = new MessageMapperRegistry(null, new SimpleMessageMapperFactoryAsync(_ => new MyDeferredCommandMessageMapperAsync()));
            using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(registry,
                new ResiliencePipelineRegistry<string>().AddBrighterDefault(), mappers,
                new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(), null,
                new FindPublicationByPublicationTopicOrRequestType(), outbox, breaker);
            var invalid = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("not JSON"));
            var valid = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("{}"));
            outbox.Add(invalid, context);
            outbox.Add(valid, context);

            //Act
            await mediator.ClearOutstandingFromOutboxAsync(2, TimeSpan.Zero, false, context, cancellationToken: timeout.Token);

            //Assert
            var outstanding = await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context)).HasSingleItem();
            await Assert.That(outstanding.Id).IsEqualTo(invalid.Id);
            await Assert.That(outstanding.Body.Value).IsEqualTo("not JSON");
            await Assert.That(breaker.TrippedTopics).DoesNotContain(topic);
            var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queue.QueueUrl, WaitTimeSeconds = 5 }, timeout.Token);
            var packet = await Assert.That(response.Messages).HasSingleItem();
            using var payload = JsonDocument.Parse(packet.Body);
            await Assert.That(payload.RootElement.GetProperty("id").GetString()).IsEqualTo(valid.Id.Value);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
