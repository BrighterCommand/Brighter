#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A batch whose <see cref="Ids"/> throws the scripted exception on its first enumeration only, and yields the ids of
/// its messages on every enumeration after that.
/// </summary>
public class ThrowingIdsBatch(IEnumerable<Message> messages, RoutingKey topic, Exception failure) : IAmAMessageBatch
{
    private readonly Message[] _messages = messages.ToArray();
    private int _enumerations;

    public RoutingKey RoutingKey { get; } = topic;

    public IEnumerable<Id> Ids()
    {
        if (Interlocked.Increment(ref _enumerations) == 1)
            throw failure;

        foreach (var message in _messages)
            yield return message.Id;
    }
}
