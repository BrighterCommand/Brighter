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
using Xunit;

namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class InMemoryLateRequeueTests
{
    [Fact]
    public void When_requeuing_after_ack_timeout_should_leave_one_message()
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
        var original = Assert.Single(consumer.Receive());

        // Act
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(consumer.Requeue(original));

        // Assert
        var pending = Assert.Single(bus.Stream(source));
        Assert.Equal(original.Id, pending.Id);
        Assert.Empty(bus.Stream(deadLetter));
    }

    [Fact]
    public void When_nacking_after_ack_timeout_should_leave_one_message()
    {
        var clock = new FakeTimeProvider();
        var bus = new InternalBus();
        var source = new RoutingKey("orders");
        using var consumer = new InMemoryMessageConsumer(source, bus, clock, ackTimeout: TimeSpan.FromSeconds(1));
        bus.Enqueue(new Message(new MessageHeader(Guid.NewGuid().ToString(), source, MessageType.MT_EVENT),
            new MessageBody("order")));
        var original = Assert.Single(consumer.Receive());

        clock.Advance(TimeSpan.FromSeconds(2));
        consumer.Nack(original);

        Assert.Equal(original.Id, Assert.Single(bus.Stream(source)).Id);
    }

    [Fact]
    public void When_acknowledging_an_expired_delivery_should_keep_the_redelivery_locked()
    {
        var clock = new FakeTimeProvider();
        var bus = new InternalBus();
        var source = new RoutingKey("orders");
        using var consumer = new InMemoryMessageConsumer(source, bus, clock, ackTimeout: TimeSpan.FromSeconds(1));
        bus.Enqueue(new Message(new MessageHeader(Guid.NewGuid().ToString(), source, MessageType.MT_EVENT),
            new MessageBody("order")));
        var original = Assert.Single(consumer.Receive());
        clock.Advance(TimeSpan.FromSeconds(2));
        var current = Assert.Single(consumer.Receive());

        consumer.Acknowledge(original);

        Assert.Equal(original.Id, current.Id);
        Assert.True(consumer.Requeue(current));
        Assert.Equal(original.Id, Assert.Single(bus.Stream(source)).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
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
        var original = Assert.Single(consumer.Receive());
        clock.Advance(TimeSpan.FromSeconds(2));

        var delay = TimeSpan.FromSeconds(30);
        var result = useAsync
            ? await consumer.RequeueAsync(original, delay)
            : consumer.Requeue(original, delay);

        Assert.False(result);
        Assert.Empty(Fake.GetCalls(scheduler));
        Assert.Equal(original.Id, Assert.Single(bus.Stream(source)).Id);
    }
}
