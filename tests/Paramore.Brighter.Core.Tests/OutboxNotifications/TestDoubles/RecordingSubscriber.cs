#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// Reads a channel until it closes and keeps what it read.
/// </summary>
public class RecordingSubscriber
{
    private readonly List<OutboxNotification> _received = [];
    private readonly Task _reading;

    public RecordingSubscriber(IAmAnOutboxNotificationChannel channel)
    {
        _reading = Task.Run(async () =>
        {
            await foreach (var notification in channel.ReadAllAsync())
            {
                _received.Add(notification);
            }
        });
    }

    public async Task<IReadOnlyList<OutboxNotification>> ReceivedWhenClosedAsync()
    {
        await _reading.WaitAsync(TimeSpan.FromSeconds(5));
        return _received;
    }
}
