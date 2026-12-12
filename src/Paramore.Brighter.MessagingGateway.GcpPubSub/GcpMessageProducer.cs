using System.Diagnostics;
using Google.Cloud.PubSub.V1;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Tasks;

namespace Paramore.Brighter.MessagingGateway.GcpPubSub;

/// <summary>
/// A message producer for Google Cloud Pub/Sub, responsible for sending messages to a specific topic.
/// It implements synchronous, asynchronous, and bulk sending, and supports delayed messaging via a scheduler.
/// </summary>
/// <param name="client">The Google <see cref="PublisherClient"/> used to publish messages.</param>
/// <param name="publication">The publication this producer sends to.</param>
/// <param name="instrumentation">The instrumentation options for the producer's spans.</param>
/// <param name="enableMessageOrdering">
/// Whether <paramref name="client"/> was built with message ordering enabled. When <c>null</c>, the publication's
/// <see cref="GcpPublication.EnableMessageOrdering"/> is used. A message's partition key is sent as the Pub/Sub ordering
/// key only when ordering is enabled, as the client refuses an ordering key otherwise.
/// </param>
public class GcpMessageProducer(
    PublisherClient client,
    GcpPublication publication,
    InstrumentationOptions instrumentation = InstrumentationOptions.None,
    bool? enableMessageOrdering = null)
    : IAmAMessageProducerAsync, IAmAMessageProducerSync, IAmABulkMessageProducerAsync
{
    private readonly bool _enableMessageOrdering = enableMessageOrdering ?? publication.EnableMessageOrdering;

    /// <summary>
    /// Gets the publication configuration for this producer.
    /// </summary>
    public Publication Publication => publication;

    /// <summary>
    /// Gets or sets the OpenTelemetry/DiagnosticSource span associated with this producer operation.
    /// </summary>
    public Activity? Span { get; set; }

    /// <summary>
    /// Gets or sets the message scheduler used for delayed messages.
    /// </summary>
    public IAmAMessageScheduler? Scheduler { get; set; }

    /// <summary>
    /// Asynchronously sends a message without a delay.
    /// </summary>
    /// <param name="message">The message to send.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous send operation.</returns>
    public Task SendAsync(Message message, CancellationToken cancellationToken = default)
    {
        return SendWithDelayAsync(message, null, cancellationToken);
    }

    /// <summary>
    /// Asynchronously sends a message with an optional delay.
    /// If a delay is specified, it schedules the message using the configured scheduler.
    /// </summary>
    /// <param name="message">The message to send.</param>
    /// <param name="delay">The time span to delay the message sending. If null or zero, the message is sent immediately.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous send or schedule operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown if a delay is specified but the scheduler is not an <see cref="IAmAMessageSchedulerAsync"/>.</exception>
    public async Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
    {
        if (delay == null || delay == TimeSpan.Zero)
        {
            await PublishAsync(message, recordEvent: true);
        }
        else if (Scheduler is IAmAMessageSchedulerAsync scheduler)
        {
            // Schedule the message for delayed delivery
            await scheduler.ScheduleAsync(message, delay.Value, cancellationToken);
        }
        else
        {
            throw new InvalidOperationException("Scheduler must be an IAmAMessageSchedulerAsync to support delayed messages.");
        }
    }

    /// <summary>
    /// Synchronously sends a message without a delay.
    /// </summary>
    /// <param name="message">The message to send.</param>
    public void Send(Message message)
    {
        SendWithDelay(message, null);
    }

    /// <summary>
    /// Synchronously sends a message with an optional delay.
    /// It wraps the asynchronous method using <see cref="BrighterAsyncContext.Run"/>.
    /// </summary>
    /// <param name="message">The message to send.</param>
    /// <param name="delay">The time span to delay the message sending. If null or zero, the message is sent immediately.</param>
    public void SendWithDelay(Message message, TimeSpan? delay)
    {
        // Execute the asynchronous send in a way that blocks the calling thread (synchronous wrapper)
        BrighterAsyncContext.Run(() => SendWithDelayAsync(message, delay));
    }

    /// <summary>
    /// Creates batches from a collection of messages. For Google Pub/Sub, a simple batching strategy
    /// where all messages are grouped into a single logical batch is used for simplicity in this implementation,
    /// as the underlying Pub/Sub client handles the actual efficient batching.
    /// </summary>
    /// <param name="messages">The messages to batch.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that returns an enumerable of message batches.</returns>
    public ValueTask<IEnumerable<IAmAMessageBatch>> CreateBatchesAsync(IEnumerable<Message> messages,
        CancellationToken cancellationToken)
    {
        // Simple batching: treat all messages as one logical batch
        return new ValueTask<IEnumerable<IAmAMessageBatch>>([new MessageBatch(messages)]);
    }

    /// <summary>
    /// Asynchronously sends a batch of messages.
    /// Note: The current implementation iterates and publishes messages individually.
    /// The Google Pub/Sub <see cref="PublisherClient"/> handles internal batching for performance.
    /// </summary>
    /// <param name="batch">The message batch to send.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous bulk send operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown if the batch is not of type <see cref="MessageBatch"/>.</exception>
    public async Task SendAsync(IAmAMessageBatch batch, CancellationToken cancellationToken)
    {
        if (batch is not MessageBatch messageBatch)
        {
            throw new InvalidOperationException("Batch must be a message batch");
        }

        // Iterate through the messages in the batch and publish each one.
        // The underlying Google PublisherClient will buffer and batch these calls efficiently.
        foreach (var message in messageBatch.Content)
        {
            await PublishAsync(message, recordEvent: publication.MapToWire != null || publication.WireMapping != null);
        }
    }

    private Task<string> PublishAsync(Message message, bool recordEvent)
    {
        if (recordEvent)
            BrighterTracer.WriteProducerEvent(Span, MessagingSystem.PubSub, message, instrumentation);
        var projected = message;
        Dictionary<string, string>? attributes = null;
        var mapping = publication.WireMapping;
        if (mapping != null)
        {
            projected = mapping.Write(message, out attributes);
            mapping.RemoveStaleFlattenedBagEntries(projected.Header.Bag, HeaderNames.OptionalWireHeaders);
        }

        var wireMessage = Parser.ToPubSubMessage(projected, _enableMessageOrdering,
            writeBaggage: mapping?.IsMapped(WireField.Baggage) != true);
        if (mapping != null)
        {
            mapping.ValidateBagTargets((_, key) =>
            {
                wireMessage.Attributes.Remove(key);
                if (projected.Header.Bag.TryGetValue(key, out var value))
                    wireMessage.Attributes[key] = (string)value;
            });
            mapping.ValidateAttributes((_, key) =>
            {
                wireMessage.Attributes.Remove(key);
                if (attributes!.TryGetValue(key, out var value))
                    wireMessage.Attributes[key] = value;
            });
        }

        if (publication.MapToWire is { } map)
            wireMessage = map(message, wireMessage) ?? throw new InvalidOperationException("MapToWire must return a Pub/Sub message.");

        return client.PublishAsync(wireMessage);
    }

    /// <summary>
    /// Disposes of the producer resources synchronously.
    /// </summary>
    public void Dispose()
    {
        client.DisposeAsync().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Disposes of the producer resources asynchronously.
    /// </summary>
    /// <returns>A ValueTask representing the asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        await client.DisposeAsync();
    }
}
