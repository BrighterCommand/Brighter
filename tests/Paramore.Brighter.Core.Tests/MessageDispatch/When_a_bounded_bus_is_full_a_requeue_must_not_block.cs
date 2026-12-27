#region Licence

/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.Core.Tests.MessageDispatch;

/// <summary>
/// A bounded InternalBus only gains a free slot when the consumer's own pipeline drains it, so a
/// requeue (Nack, Reject, Requeue, the ack timeout) must not wait for capacity: it would wait on
/// the very pipeline that is asking, and block it forever. On a full bounded bus the delivery
/// keeps its lock instead, and the ack timeout requeues it once space exists (issue #4845).
/// </summary>
public class BoundedBusRequeueTests : IDisposable
{
    private readonly RoutingKey _topic = new("bounded-bus-requeue");
    private readonly RoutingKey _deadLetterTopic = new("bounded-bus-requeue-dlq");
    private readonly InternalBus _bus = new(boundedCapacity: 1);
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly InMemoryMessageConsumer _consumer;

    public BoundedBusRequeueTests()
    {
        _consumer = new InMemoryMessageConsumer(_topic, _bus, _timeProvider,
            deadLetterTopic: _deadLetterTopic, ackTimeout: TimeSpan.FromSeconds(30));
    }

    public void Dispose() => _consumer.Dispose();

    private Message NewMessage(string id, RoutingKey? topic = null)
        => new(new MessageHeader(id, topic ?? _topic, MessageType.MT_COMMAND),
            new MessageBody($"{{\"Id\":\"{id}\"}}"));

    [Test]
    public async Task When_requeueing_onto_a_full_bounded_bus_should_give_up_the_wait_and_keep_the_delivery()
    {
        //Arrange: the consumer holds a delivery; a producer fills the single slot the bus has
        var message = NewMessage("requeue-1");
        _bus.Enqueue(message);
        var received = _bus.Dequeue(_topic);
        await Assert.That(received.Id).IsEqualTo(message.Id);
        _bus.Enqueue(NewMessage("producer-1"));

        //Act
        var clock = Stopwatch.StartNew();
        var requeued = _consumer.Requeue(received);
        clock.Stop();

        //Assert: the requeue reports failure instead of waiting for a slot only the pump could free
        await Assert.That(requeued).IsFalse();
        await Assert.That(clock.Elapsed < TimeSpan.FromSeconds(10)).IsTrue().Because($"Requeue blocked for {clock.Elapsed}");
        await Assert.That(_bus.Stream(_topic)).HasSingleItem();
    }

    [Test]
    public async Task When_nacking_onto_a_full_bounded_bus_should_not_block_and_keep_the_delivery()
    {
        //Arrange
        var message = NewMessage("nack-1");
        _bus.Enqueue(message);
        var received = _bus.Dequeue(_topic);
        _bus.Enqueue(NewMessage("producer-1"));

        //Act
        var clock = Stopwatch.StartNew();
        _consumer.Nack(received);
        clock.Stop();

        //Assert: the nack did not block, and the delivery was not dropped — it is locked for the ack timeout
        await Assert.That(clock.Elapsed < TimeSpan.FromSeconds(10)).IsTrue().Because($"Nack blocked for {clock.Elapsed}");
        await Assert.That(_bus.Stream(_topic)).HasSingleItem();
    }

    [Test]
    public async Task When_rejecting_onto_a_full_bounded_bus_should_report_the_copy_was_not_delivered()
    {
        //Arrange: the single slot of each topic is taken, so the dead letter copy cannot be delivered
        var message = NewMessage("reject-1");
        _bus.Enqueue(message);
        var received = _bus.Dequeue(_topic);
        _bus.Enqueue(NewMessage("producer-1"));
        _bus.Enqueue(NewMessage("dlq-1", _deadLetterTopic));

        //Act
        var clock = Stopwatch.StartNew();
        var rejected = _consumer.Reject(received,
            new MessageRejectionReason(RejectionReason.DeliveryError, "handler failed"));
        clock.Stop();

        //Assert
        await Assert.That(rejected).IsFalse();
        await Assert.That(clock.Elapsed < TimeSpan.FromSeconds(10)).IsTrue().Because($"Reject blocked for {clock.Elapsed}");
        await Assert.That(_bus.Stream(_deadLetterTopic)).HasSingleItem();
        await Assert.That(_bus.Stream(_topic)).HasSingleItem();
    }

    [Test]
    public async Task When_the_bus_has_space_again_the_ack_timeout_should_requeue_the_kept_delivery()
    {
        //Arrange: a requeue that finds the bus full leaves its delivery locked
        var message = NewMessage("requeue-1");
        _bus.Enqueue(message);
        var received = _bus.Dequeue(_topic);
        _bus.Enqueue(NewMessage("producer-1"));
        await Assert.That(_consumer.Requeue(received)).IsFalse();

        //Act: drain the bus, then let the ack timeout run
        _bus.Dequeue(_topic);
        _timeProvider.Advance(TimeSpan.FromSeconds(31));

        //Assert: the kept delivery is back on the bus for redelivery
        await Assert.That(SpinWait.SpinUntil(() => _bus.Stream(_topic).Count() == 1, TimeSpan.FromSeconds(5))).IsTrue()
            .Because("the ack timeout did not requeue the kept delivery");
        await Assert.That(_bus.Stream(_topic).Single().Id).IsEqualTo(received.Id);
    }
}
