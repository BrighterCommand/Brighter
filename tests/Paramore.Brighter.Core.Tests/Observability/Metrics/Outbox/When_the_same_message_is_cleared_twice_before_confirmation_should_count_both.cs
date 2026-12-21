#region Licence
/* The MIT License (MIT)
Copyright © 2026 Sanzar Rehman <47343673+SanzarRehman@users.noreply.github.com>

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

using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Confirmation.TestDoubles;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Observability.Metrics.Outbox;

public class When_the_same_message_is_cleared_twice_before_confirmation_should_count_both
{
    private readonly RoutingKey _topic = new("t");
    private readonly SpyOutboxMeter _meter = new();
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly CountingOutbox _outbox;
    private readonly StubConfirmingProducerAsync _producer;
    private readonly OutboxProducerMediator<Message, CommittableTransaction> _mediator;

    public When_the_same_message_is_cleared_twice_before_confirmation_should_count_both()
    {
        _outbox = new CountingOutbox(_timeProvider);
        _producer = new StubConfirmingProducerAsync(_topic);

        _mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer> { { _topic, _producer } }),
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: _outbox,
            timeProvider: _timeProvider,
            outboxMeter: _meter);
    }

    [Test]
    public async Task When_the_same_message_is_cleared_twice_before_confirmation_should_count_both_()
    {
        // Arrange
        var context = new RequestContext();
        var message = new Message(
            new MessageHeader(Id.Random(), _topic, MessageType.MT_COMMAND, timeStamp: _timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await _outbox.AddAsync(message, context);

        // Act: two clears of the same id are both sent before either confirmation arrives,
        // as when two explicit ClearOutbox calls race
        await _mediator.ClearOutboxAsync([message.Id], context);
        await _mediator.ClearOutboxAsync([message.Id], context);
        var confirmation = new PublishConfirmationResult(true, message.Id, _topic, null);
        await _producer.RaiseConfirmationAsync(confirmation);
        await _producer.RaiseConfirmationAsync(confirmation);

        // Assert: each confirmed send is counted, as when the two clears run one after the other
        await Assert.That(_meter.Cleared.Count).IsEqualTo(2);
        foreach (var c in _meter.Cleared)
        {
            await Assert.That(c.Source).IsEqualTo(OutboxClearSource.Explicit);
        }
        await Assert.That(_meter.Durations.Count).IsEqualTo(2);
    }
}
