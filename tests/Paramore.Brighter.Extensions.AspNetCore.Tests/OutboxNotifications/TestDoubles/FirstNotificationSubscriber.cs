#region Licence
/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A hosted service that reads one publication's outbox notifications and keeps the first it receives.
/// </summary>
public sealed class FirstNotificationSubscriber(IAmAnOutboxNotificationRegistry registry, RoutingKey topic) : BackgroundService
{
    private readonly TaskCompletionSource<OutboxNotification> _first =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes with the first notification the subscriber reads.
    /// </summary>
    public Task<OutboxNotification> First => _first.Task;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var notification in registry.LookupBy(topic).ReadAllAsync(stoppingToken))
                _first.TrySetResult(notification);
        }
        catch (Exception exception)
        {
            _first.TrySetException(exception);
        }
    }
}
