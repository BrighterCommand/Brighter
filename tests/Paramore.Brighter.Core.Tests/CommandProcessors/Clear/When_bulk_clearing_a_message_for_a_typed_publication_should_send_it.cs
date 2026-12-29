#region Licence

/* The MIT License (MIT)
Copyright © 2026 lumpenop <68418005+lumpenop@users.noreply.github.com>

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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.CommandProcessors.Clear;

public class CommandProcessorBulkClearTypedPublicationAsyncTests
{
    private readonly RoutingKey _routingKey = new("MyCommand");
    private readonly Message _message;
    private readonly InMemoryOutbox _outbox;
    private readonly InternalBus _internalBus = new();
    private readonly IAmAnOutboxProducerMediator _mediator;

    public CommandProcessorBulkClearTypedPublicationAsyncTests()
    {
        var timeProvider = new FakeTimeProvider();
        var cloudEventsType = new CloudEventsType("order.placed");

        var messageProducer = new InMemoryMessageProducer(_internalBus,
            new Publication { Topic = _routingKey, Type = cloudEventsType, RequestType = typeof(MyCommand) });

        _message = new Message(
            new MessageHeader(Id.Random(), _routingKey, MessageType.MT_COMMAND, type: cloudEventsType),
            new MessageBody("{}"));

        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { new ProducerKey(_routingKey, cloudEventsType), messageProducer }
        });

        var tracer = new BrighterTracer(timeProvider);
        _outbox = new InMemoryOutbox(timeProvider) { Tracer = tracer };

        _mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(null, new SimpleMessageMapperFactoryAsync(_ => new MyCommandMessageMapperAsync())),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer,
            new FindPublicationByPublicationTopicOrRequestType(),
            _outbox
        );
    }

    [Test]
    public async Task When_bulk_clearing_a_message_for_a_typed_publication_should_send_it()
    {
        var context = new RequestContext();
        await _outbox.AddAsync(_message, context);

        await _mediator.ClearOutstandingFromOutboxAsync(
            amountToClear: 10,
            minimumAge: TimeSpan.Zero,
            useBulk: true,
            requestContext: context);

        var sent = _internalBus.Stream(_routingKey).ToArray();
        await Assert.That(sent).HasSingleItem();
        await Assert.That(sent[0].Id).IsEqualTo(_message.Id);
    }
}
