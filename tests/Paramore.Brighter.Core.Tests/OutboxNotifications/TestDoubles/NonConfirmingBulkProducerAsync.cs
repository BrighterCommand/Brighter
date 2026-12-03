#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A bulk producer without publish confirmation. It puts the messages it is given in one batch, and every batch send
/// throws the scripted exception, or succeeds when none is scripted.
/// </summary>
public class NonConfirmingBulkProducerAsync(
    RoutingKey topic,
    Exception? failure = null,
    Func<IEnumerable<Message>, IAmAMessageBatch>? batchFactory = null) : IAmABulkMessageProducerAsync
{
    private readonly Func<IEnumerable<Message>, IAmAMessageBatch> _batchFactory =
        batchFactory ?? (messages => new MessageBatch(messages));

    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public ValueTask<IEnumerable<IAmAMessageBatch>> CreateBatchesAsync(
        IEnumerable<Message> messages, CancellationToken cancellationToken)
        => new([_batchFactory(messages)]);

    public Task SendAsync(IAmAMessageBatch batch, CancellationToken cancellationToken)
        => failure is null ? Task.CompletedTask : throw failure;
}
