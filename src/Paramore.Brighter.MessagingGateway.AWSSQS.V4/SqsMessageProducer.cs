#region Licence

/* The MIT License (MIT)
Copyright © 2022 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Tasks;

namespace Paramore.Brighter.MessagingGateway.AWSSQS.V4;

/// <summary>
/// The SQS Message producer
/// </summary>
public partial class SqsMessageProducer : AwsMessagingGateway, IAmAMessageProducerAsync, IAmAMessageProducerSync, IAmABulkMessageProducerAsync
{
    private readonly SqsPublication _publication;
    private readonly AWSClientFactory _clientFactory;
    private readonly InstrumentationOptions _instrumentation;

    /// <summary>
    /// The publication configuration for this producer
    /// </summary>
    public Publication Publication => _publication;

    /// <summary>
    /// The OTel Span we are writing Producer events too
    /// </summary>
    public Activity? Span { get; set; }

    /// <inheritdoc />
    public IAmAMessageScheduler? Scheduler { get; set; }

    /// <summary>
    /// Initialize a new instance of the <see cref="SqsMessageProducer"/>.
    /// </summary>
    /// <param name="connection">How do we connect to AWS in order to manage middleware</param>
    /// <param name="publication">Configuration of a producer. Required.</param>
    /// <param name="instrumentation"></param>
    public SqsMessageProducer(AWSMessagingGatewayConnection connection, 
        SqsPublication publication,
        InstrumentationOptions instrumentation = InstrumentationOptions.All)
        : base(connection)
    {
        _publication = publication ?? throw new ArgumentNullException(nameof(publication));
        if (_publication.ChannelName is null) 
            throw new InvalidOperationException($"We must have a valid Channel Name on the Publication, either a queue name or a Url");
        _clientFactory = new AWSClientFactory(connection);
        _instrumentation = instrumentation;

        if (publication.FindQueueBy == QueueFindBy.Url)
        {
            ChannelQueueUrl = publication.ChannelName!.Value;
        }
    }

    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    public void Dispose()
    {
    }

    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    public ValueTask DisposeAsync() => new();

    /// <summary>
    /// Confirm the queue exists.
    /// </summary>
    /// <param name="queue">The queue name.</param>
    public bool ConfirmQueueExists(string? queue = null)
        => BrighterAsyncContext.Run(() => ConfirmQueueExistsAsync());

    /// <summary>
    /// Confirm the queue exists.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>Return true if the queue exists otherwise return false</returns>
    public async Task<bool> ConfirmQueueExistsAsync(CancellationToken cancellationToken = default)
    {
        //Only do this on first send for a queue for efficiency; won't auto-recreate when goes missing at runtime as a result
        if (!string.IsNullOrEmpty(ChannelQueueUrl))
            return true;
        
        if (_publication is null)
            throw new ConfigurationException("No publication specified for producer");
        
        if (_publication.ChannelName is null)
            throw new ConfigurationException("No channel name specified for publication");

        var queueUrl = await EnsureQueueAsync(
            _publication.ChannelName!,
            _publication.ChannelType,
            _publication.FindQueueBy,
            _publication.QueueAttributes,
            _publication.MakeChannels,
            cancellationToken);
        
        ChannelQueueUrl = queueUrl;

        return !string.IsNullOrEmpty(queueUrl);
    }

    /// <inheritdoc />
    public async Task SendAsync(Message message, CancellationToken cancellationToken = default)
        => await SendWithDelayAsync(message, TimeSpan.Zero, cancellationToken);

    /// <inheritdoc />
    /// <exception cref="ConfigurationException">
    /// The delay requires scheduling, but no supported message scheduler is configured.
    /// </exception>
    public async Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        => await SendWithDelayAsync(message, delay, true, cancellationToken);
    
    
    private async Task SendWithDelayAsync(Message message, TimeSpan? delay, bool useAsyncScheduler, CancellationToken cancellationToken = default)
    {
        if (_publication is null)
            throw new ConfigurationException("No publication specified for producer");
        
        delay ??= TimeSpan.Zero;
        // FIFO has no per-message delay; Standard supports at most 15 minutes natively.
        if (delay > TimeSpan.Zero &&
            (_publication.QueueAttributes.Type == SqsType.Fifo || delay > TimeSpan.FromMinutes(15)))
        {
            if (useAsyncScheduler)
            {
                if (Scheduler is IAmAMessageSchedulerAsync schedulerAsync)
                {
                    await schedulerAsync.ScheduleAsync(message, delay.Value, cancellationToken);
                    return;
                }

                if (Scheduler is IAmAMessageSchedulerSync schedulerSync)
                {
                    schedulerSync.Schedule(message, delay.Value);
                    return;
                }
            }
            else
            {
                if (Scheduler is IAmAMessageSchedulerSync schedulerSync)
                {
                    schedulerSync.Schedule(message, delay.Value);
                    return;
                }

                if (Scheduler is IAmAMessageSchedulerAsync schedulerAsync)
                {
                    await schedulerAsync.ScheduleAsync(message, delay.Value, cancellationToken);
                    return;
                }
            }

            throw new ConfigurationException(
                $"SqsMessageProducer: delay of {delay} was requested but no usable scheduler is configured; configure a scheduler via MessageSchedulerFactory.");
        }
        
        BrighterTracer.WriteProducerEvent(Span, MessagingSystem.AWSSQS, message, _instrumentation);
        Log.PublishingMessage(s_logger, message.Header.Topic.Value, message.Id.Value, message.Body);

        await ConfirmQueueExistsAsync(cancellationToken);

        using var client = _clientFactory.CreateSqsClient();
        var sender = new SqsMessageSender(ChannelQueueUrl!, client, _publication);
        var messageId = await sender.SendAsync(message, delay, cancellationToken);

        if (messageId == null)
        {
            throw new InvalidOperationException(
                $"Failed to publish message with topic {message.Header.Topic} and id {message.Id} and message: {message.Body}");
        }

        Log.PublishedMessage(s_logger, message.Header.Topic.Value, message.Id.Value, messageId);
    }

    /// <inheritdoc />
    /// <remarks>Chunks into batches of 10, the SQS SendMessageBatch limit. All messages
    /// must share one topic, mirroring the Azure Service Bus bulk producer.</remarks>
    public ValueTask<IEnumerable<IAmAMessageBatch>> CreateBatchesAsync(
        IEnumerable<Message> messages, CancellationToken cancellationToken)
    {
        var list = messages.ToList();
        var topics = list.Select(m => m.Header.Topic).Distinct().ToArray();
        if (topics.Length > 1)
            throw new InvalidOperationException(
                $"Cannot bulk send for multiple topics, {topics.Length} topics requested");

        var batches = new List<IAmAMessageBatch>();
        for (var i = 0; i < list.Count; i += 10)
            batches.Add(new MessageBatch(list.Skip(i).Take(10).ToList()));
        return new ValueTask<IEnumerable<IAmAMessageBatch>>(batches);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The batch was not created by
    /// <see cref="CreateBatchesAsync"/>, or SQS rejected one or more entries.</exception>
    public async Task SendAsync(IAmAMessageBatch batch, CancellationToken cancellationToken)
    {
        if (batch is not MessageBatch messageBatch)
            throw new InvalidOperationException(
                $"{nameof(SendAsync)} only supports batches created by {nameof(CreateBatchesAsync)}");

        var messages = messageBatch.Content.ToList();
        foreach (var message in messages)
            BrighterTracer.WriteProducerEvent(Span, MessagingSystem.AWSSQS, message, _instrumentation);

        await ConfirmQueueExistsAsync(cancellationToken);
        using var client = _clientFactory.CreateSqsClient();
        var sender = new SqsMessageSender(ChannelQueueUrl!, client, _publication);
        await sender.SendBatchAsync(messages, cancellationToken);
    }

    public void Send(Message message) => SendWithDelay(message, null);

    /// <inheritdoc />
    /// <exception cref="ConfigurationException">
    /// The delay requires scheduling, but no supported message scheduler is configured.
    /// </exception>
    public void SendWithDelay(Message message, TimeSpan? delay)
        => BrighterAsyncContext.Run(() => SendWithDelayAsync(message, delay, false));


    private static partial class Log
    {
        [LoggerMessage(LogLevel.Debug, "SQSMessageProducer: Publishing message with topic {Topic} and id {Id} and message: {Request}")]
        public static partial void PublishingMessage(ILogger logger, string topic, string id, MessageBody request);

        [LoggerMessage(LogLevel.Debug, "SQSMessageProducer: Published message with topic {Topic}, Brighter messageId {MessageId} and SNS messageId {SNSMessageId}")]
        public static partial void PublishedMessage(ILogger logger, string topic, string messageId, string snsMessageId);
    }
}
