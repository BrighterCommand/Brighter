using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

/// <summary>
/// Rejects each of the chosen messages with the exception chosen for it, and accepts the others.
/// </summary>
public class RejectingArchiveProvider(IReadOnlyDictionary<Id, Exception> rejections) : IAmAnArchiveProvider
{
    public void ArchiveMessage(Message message)
    {
        if (rejections.TryGetValue(message.Id, out var rejection))
            throw rejection;
    }

    public Task ArchiveMessageAsync(Message message, CancellationToken cancellationToken)
    {
        ArchiveMessage(message);
        return Task.CompletedTask;
    }

    public Task<Id[]> ArchiveMessagesAsync(Message[] messages, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
