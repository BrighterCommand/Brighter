using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

/// <summary>
/// An archive provider that copies the bag of each message when it receives it, as a provider that uploads the message would.
/// </summary>
public class BagCopyingArchiveProvider : IAmAnArchiveProvider
{
    public Dictionary<string, Dictionary<string, object>> BagsAtArchive { get; } = new();

    public void ArchiveMessage(Message message) =>
        BagsAtArchive.Add(message.Id.Value, new Dictionary<string, object>(message.Header.Bag));

    public Task ArchiveMessageAsync(Message message, CancellationToken cancellationToken)
    {
        ArchiveMessage(message);
        return Task.CompletedTask;
    }

    public Task<Id[]> ArchiveMessagesAsync(Message[] messages, CancellationToken cancellationToken)
    {
        foreach (var message in messages)
        {
            ArchiveMessage(message);
        }

        return Task.FromResult(messages.Select(message => message.Id).ToArray());
    }
}
