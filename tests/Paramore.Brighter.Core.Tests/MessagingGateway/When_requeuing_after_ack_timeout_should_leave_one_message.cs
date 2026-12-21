#region Licence
/* The MIT License (MIT)
Copyright © 2026 Emre Öcel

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
using System.Threading.Tasks;
using FakeItEasy;
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class InMemoryLateRequeueTests
{
    [Test]
    public async Task When_requeuing_after_ack_timeout_should_leave_one_message()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var bus = new InternalBus();
        var source = new RoutingKey("orders");
        var deadLetter = new RoutingKey("orders.dlq");
        using var consumer = new InMemoryMessageConsumer(source, bus, clock, deadLetter,
            ackTimeout: TimeSpan.FromSeconds(1));
        bus.Enqueue(new Message(new MessageHeader(Guid.NewGuid().ToString(), source, MessageType.MT_EVENT),
            new MessageBody("order")));
        var original = await Assert.That(consumer.Receive()).HasSingleItem();

        // Act
        clock.Advance(TimeSpan.FromSeconds(2));
        await Assert.That(consumer.Requeue(original)).IsFalse();

        // Assert
        var pending = await Assert.That(bus.Stream(source)).HasSingleItem();
        await Assert.That(pending.Id).IsEqualTo(original.Id);
        await Assert.That(bus.Stream(deadLetter)).IsEmpty();
    }

    [Test]
    public async Task When_nacking_after_ack_timeout_should_leave_one_message()
    {
        var clock = new FakeTimeProvider();
        var bus = new InternalBus();
        var source = new RoutingKey("orders");
        using var consumer = new InMemoryMessageConsumer(source, bus, clock, ackTimeout: TimeSpan.FromSeconds(1));
        bus.Enqueue(new Message(new MessageHeader(Guid.NewGuid().ToString(), source, MessageType.MT_EVENT),
            new MessageBody("order")));
        var original = await Assert.That(consumer.Receive()).HasSingleItem();

        clock.Advance(TimeSpan.FromSeconds(2));
        consumer.Nack(original);

        await Assert.That((await Assert.That(bus.Stream(source)).HasSingleItem()).Id).IsEqualTo(original.Id);
    }

    [Test]
    public async Task When_acknowledging_an_expired_delivery_should_keep_the_redelivery_locked()
    {
        var clock = new FakeTimeProvider();
        var bus = new InternalBus();
        var source = new RoutingKey("orders");
        using var consumer = new InMemoryMessageConsumer(source, bus, clock, ackTimeout: TimeSpan.FromSeconds(1));
        bus.Enqueue(new Message(new MessageHeader(Guid.NewGuid().ToString(), source, MessageType.MT_EVENT),
            new MessageBody("order")));
        var original = await Assert.That(consumer.Receive()).HasSingleItem();
        clock.Advance(TimeSpan.FromSeconds(2));
        var current = await Assert.That(consumer.Receive()).HasSingleItem();

        consumer.Acknowledge(original);

        await Assert.That(current.Id).IsEqualTo(original.Id);
        await Assert.That(consumer.Requeue(current)).IsTrue();
        await Assert.That((await Assert.That(bus.Stream(source)).HasSingleItem()).Id).IsEqualTo(original.Id);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_requeuing_an_expired_delivery_with_delay_should_skip_scheduling(bool useAsync)
    {
        var clock = new FakeTimeProvider();
        var bus = new InternalBus();
        var source = new RoutingKey("orders");
        IAmAMessageScheduler scheduler = useAsync
            ? A.Fake<IAmAMessageSchedulerAsync>()
            : A.Fake<IAmAMessageSchedulerSync>();
        using var consumer = new InMemoryMessageConsumer(source, bus, clock,
            ackTimeout: TimeSpan.FromSeconds(1), scheduler: scheduler);
        bus.Enqueue(new Message(new MessageHeader(Guid.NewGuid().ToString(), source, MessageType.MT_EVENT),
            new MessageBody("order")));
        var original = await Assert.That(consumer.Receive()).HasSingleItem();
        clock.Advance(TimeSpan.FromSeconds(2));

        var delay = TimeSpan.FromSeconds(30);
        var result = useAsync
            ? await consumer.RequeueAsync(original, delay)
            : consumer.Requeue(original, delay);

        await Assert.That(result).IsFalse();
        await Assert.That(Fake.GetCalls(scheduler)).IsEmpty();
        await Assert.That((await Assert.That(bus.Stream(source)).HasSingleItem()).Id).IsEqualTo(original.Id);
    }
}
