using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

/// <summary>
/// Keeps each message it accepts in a list, throws on a chosen message until the test turns the failure off,
/// and accepts a message it already holds.
/// </summary>
public class ScriptedFailingArchiveProvider(Id failingId) : IAmAnArchiveProvider
{
    private readonly List<Message> _accepted = [];
    private bool _failing = true;

    public IReadOnlyList<Message> Accepted => _accepted;

    public void StopFailing() => _failing = false;

    public void ArchiveMessage(Message message)
    {
        if (_failing && message.Id == failingId)
            throw new InvalidOperationException("archive provider unavailable");
        if (_accepted.All(held => held.Id != message.Id))
            _accepted.Add(message);
    }

    public Task ArchiveMessageAsync(Message message, CancellationToken cancellationToken)
    {
        ArchiveMessage(message);
        return Task.CompletedTask;
    }

    public Task<Id[]> ArchiveMessagesAsync(Message[] messages, CancellationToken cancellationToken)
    {
        foreach (var message in messages)
            ArchiveMessage(message);
        return Task.FromResult(messages.Select(message => message.Id).ToArray());
    }
}
