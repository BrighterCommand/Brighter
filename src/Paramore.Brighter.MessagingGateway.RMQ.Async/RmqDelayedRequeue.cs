#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili <a.ushikishvili@gmail.com>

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
using System.Threading;
using System.Threading.Tasks;
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async;

internal static class RmqDelayedRequeue
{
    internal static async Task EnsureTopologyAsync(IChannel channel, string prefix, ChannelName queue,
        OnMissingChannel mode, CancellationToken cancellationToken)
    {
        if (mode == OnMissingChannel.Assume)
            return;

        var deliveryExchange = prefix + ".delivery";
        if (mode == OnMissingChannel.Validate)
        {
            await channel.ExchangeDeclarePassiveAsync(deliveryExchange, cancellationToken: cancellationToken);
            for (var level = 0; level < RmqRetry.LEVELS; level++)
            {
                await channel.ExchangeDeclarePassiveAsync(RmqRetry.Stage(prefix, level), cancellationToken: cancellationToken);
                await channel.QueueDeclarePassiveAsync(RmqRetry.Stage(prefix, level), cancellationToken: cancellationToken);
            }
            return;
        }

        await channel.ExchangeDeclareAsync(deliveryExchange, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);
        await channel.QueueBindAsync(queue.Value, deliveryExchange, "#." + RmqRetry.Destination(queue.Value), cancellationToken: cancellationToken);
        var next = deliveryExchange;
        for (var level = 0; level < RmqRetry.LEVELS; level++)
        {
            var stage = RmqRetry.Stage(prefix, level);
            await channel.ExchangeDeclareAsync(stage, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);
            var arguments = new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-message-ttl"] = 1000 * (1 << level),
                ["x-overflow"] = "reject-publish",
                ["x-dead-letter-strategy"] = "at-least-once",
                ["x-dead-letter-exchange"] = next
            };
            await channel.QueueDeclareAsync(stage, durable: true, exclusive: false, autoDelete: false, arguments: arguments, cancellationToken: cancellationToken);
            await channel.QueueBindAsync(stage, stage, RmqRetry.Binding(level, "1"), cancellationToken: cancellationToken);
            await channel.ExchangeBindAsync(next, stage, RmqRetry.Binding(level, "0"), cancellationToken: cancellationToken);
            next = stage;
        }
    }
}
