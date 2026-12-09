using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

/// <summary>
/// Keeps each message it accepts in a list, and throws when the token it is given is cancelled.
/// </summary>
public class TokenObservingArchiveProvider : IAmAnArchiveProvider
{
    private readonly List<Message> _accepted = [];

    public IReadOnlyList<Message> Accepted => _accepted;

    public void ArchiveMessage(Message message) => _accepted.Add(message);

    public Task ArchiveMessageAsync(Message message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArchiveMessage(message);
        return Task.CompletedTask;
    }

    public Task<Id[]> ArchiveMessagesAsync(Message[] messages, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var message in messages)
            ArchiveMessage(message);
        return Task.FromResult(messages.Select(message => message.Id).ToArray());
    }
}
