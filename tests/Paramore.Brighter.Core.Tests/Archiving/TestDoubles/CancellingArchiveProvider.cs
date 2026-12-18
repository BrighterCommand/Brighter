using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

/// <summary>
/// Cancels the run while it holds the first message it receives, and throws the cancellation.
/// </summary>
public class CancellingArchiveProvider(CancellationTokenSource run) : IAmAnArchiveProvider
{
    private readonly List<Id> _received = [];

    public IReadOnlyList<Id> Received => _received;

    public void ArchiveMessage(Message message) => throw new NotSupportedException();

    public Task ArchiveMessageAsync(Message message, CancellationToken cancellationToken)
    {
        _received.Add(message.Id);
        run.Cancel();
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task<Id[]> ArchiveMessagesAsync(Message[] messages, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
