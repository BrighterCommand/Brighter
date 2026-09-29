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
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;

/// <summary>
/// Creates in-memory channels whose consumers tell a <see cref="DrainSignal"/> when a receive finds nothing.
/// </summary>
internal sealed class DrainSignallingChannelFactory(DrainSignal signal, InternalBus bus, TimeProvider timeProvider) : IAmAChannelFactory
{
    public IAmAChannelSync CreateSyncChannel(Subscription subscription)
        => new Channel(subscription.ChannelName, subscription.RoutingKey, CreateConsumer(subscription), subscription.BufferSize);

    public IAmAChannelAsync CreateAsyncChannel(Subscription subscription)
        => new ChannelAsync(subscription.ChannelName, subscription.RoutingKey, CreateConsumer(subscription), subscription.BufferSize);

    public Task<IAmAChannelAsync> CreateAsyncChannelAsync(Subscription subscription, CancellationToken cancellationToken = default)
        => Task.FromResult(CreateAsyncChannel(subscription));

    private DrainSignallingConsumer CreateConsumer(Subscription subscription)
        => signal.Observe(new InMemoryMessageConsumer(
            subscription.RoutingKey,
            bus,
            timeProvider,
            Initializer.TestLoggerFactory,
            (subscription as IUseBrighterDeadLetterSupport)?.DeadLetterRoutingKey,
            (subscription as IUseBrighterInvalidMessageSupport)?.InvalidMessageRoutingKey));
}
