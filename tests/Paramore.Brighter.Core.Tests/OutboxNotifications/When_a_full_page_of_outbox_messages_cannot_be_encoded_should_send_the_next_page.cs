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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class OutboxEncodingPaginationTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_a_full_page_of_outbox_messages_cannot_be_encoded_should_send_the_next_page(bool useBulk)
    {
        //Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var clock = new FakeTimeProvider();
        var orders = new RoutingKey("orders");
        var producer = new InMemoryWireMessageProducer(new Publication
        {
            Topic = orders,
            WireMapping = new WireMessageMapping().Map(WireField.MessageId, WireTarget.Body("id"))
        });
        using var registry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(registry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(clock);
        var breaker = new InMemoryOutboxCircuitBreaker();
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            registry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox, breaker, timeProvider: clock, notifications: notifications);
        var context = new RequestContext();
        foreach (var (id, body) in new[] { ("bad-1", "plain text"), ("bad-2", "[]"), ("valid", "{}") })
        {
            var header = new MessageHeader(new Id(id), orders, MessageType.MT_EVENT, timeStamp: clock.GetUtcNow());
            await outbox.AddAsync(new Message(header, new MessageBody(body)), context);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(2, TimeSpan.Zero, useBulk, context, cancellationToken: timeout.Token);
        notifications.Dispose();

        //Assert
        await Assert.That((await Assert.That(producer.SentIds).HasSingleItem()).Value).IsEqualTo("valid");
        var outstanding = outbox.OutstandingMessages(TimeSpan.Zero, context);
        await Assert.That(outstanding.Select(m => m.Id.Value)).IsEquivalentTo(["bad-1", "bad-2"], CollectionOrdering.Matching);
        await Assert.That(breaker.TrippedTopics).DoesNotContain(orders);

        var failures = await subscriber.ReceivedWhenClosedAsync();
        if (useBulk)
        {
            await Assert.That(failures).IsEmpty();
        }
        else
        {
            await Assert.That(failures.Select(n => n.MessageId.Value)).IsEquivalentTo(["bad-1", "bad-2"], CollectionOrdering.Matching);
            foreach (var n in failures)
            {
                await Assert.That(n.Kind).IsEqualTo(OutboxNotificationKind.SendFailed);
                await Assert.That(n.Exception).IsTypeOf<WireMappingException>();
            }
        }
    }
}
