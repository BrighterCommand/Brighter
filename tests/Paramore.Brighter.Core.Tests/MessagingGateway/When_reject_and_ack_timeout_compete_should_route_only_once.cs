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
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class InMemoryRejectTimeoutTests
{
    [Test]
    [Arguments(500, false)]
    [Arguments(2000, true)]
    public async Task When_reject_and_ack_timeout_compete_should_route_only_once(int rejectAfterMilliseconds, bool timeoutWon)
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
        clock.Advance(TimeSpan.FromMilliseconds(rejectAfterMilliseconds));
        await Assert.That(consumer.Reject(original)).IsEqualTo(!timeoutWon);
        clock.Advance(TimeSpan.FromSeconds(2));

        // Assert
        var destination = timeoutWon ? source : deadLetter;
        var pending = await Assert.That(bus.Stream(destination)).HasSingleItem();
        await Assert.That(bus.Stream(timeoutWon ? deadLetter : source)).IsEmpty();
        await Assert.That(pending.Header.Topic).IsEqualTo(destination);
        await Assert.That(original.Header.Topic).IsEqualTo(source);
        await Assert.That(pending.Id).IsEqualTo(original.Id);
    }
}
