#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili <a.ushikishvili@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */
#endregion

using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using Paramore.Brighter.Outbox.Sqlite;
using Polly.Registry;
using RabbitMQ.Client;
using Paramore.Brighter.RMQ.Async.Tests.TestDoubles;
using DeferredPump = Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.NativeQuorum.ConformanceDeferredPump;
using Xunit;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.NativeDelay;

[Trait("Category", "RMQNativeDelay")]
[Collection("RMQNativeDelay")]
public class RmqNativeDelayTests : IAsyncLifetime
{
    private static readonly Uri s_brokerUri = new(
        Environment.GetEnvironmentVariable("RMQ_NATIVE_DELAY_URI") ?? "amqp://guest:guest@localhost:5673/%2f");
    private bool _privateTopology;
    private readonly string _exchangeName = $"brighter.native-delay.{Guid.NewGuid():N}";
    private readonly ChannelName _queueName = new(Guid.NewGuid().ToString());
    private readonly ChannelName _otherQueueName = new(Guid.NewGuid().ToString());
    private readonly RoutingKey _topic = new("native.delay.original");
    private IConnection _broker = null!;

    public async Task InitializeAsync()
    {
        _broker = await new ConnectionFactory { Uri = s_brokerUri }.CreateConnectionAsync();
    }

    [Theory]
    [InlineData("cloudEvents:source", "cloudEvents:id")]
    [InlineData("cloudEvents_source", "cloudEvents_id")]
    public async Task When_sources_share_an_event_id_should_retry_each_payload(string sourceHeader, string idHeader)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.UseRequeueOutbox(new InMemoryOutbox(TimeProvider.System), _topic);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        foreach (var tenant in new[] { "A", "B" })
        {
            var properties = new BasicProperties();
            properties.ContentType = properties.Type = "text/plain";
            properties.Headers = new Dictionary<string, object> { [sourceHeader] = "urn:tenant:" + tenant, [idHeader] = "shared-id" };
            await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, Encoding.UTF8.GetBytes(tenant));
        }

        //Act
        await using (var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Assume, loggerFactory: NullLoggerFactory.Instance))
        {
            foreach (var tenant in new[] { "A", "B" })
            {
                var received = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal("urn:tenant:" + tenant, received.Header.Source.ToString());
                Assert.True(await consumer.RequeueAsync(received, TimeSpan.Zero));
            }
        }

        //Assert
        var retryIds = new HashSet<string>();
        foreach (var tenant in new[] { "A", "B" })
        {
            var retry = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
            Assert.NotNull(retry);
            Assert.Equal(tenant, Encoding.UTF8.GetString(retry.Body.ToArray()));
            Assert.True(retryIds.Add(retry.BasicProperties.MessageId!));
            foreach (var key in new[] { "cloudEvents:source", "cloudEvents_source" })
                Assert.Equal("urn:tenant:" + tenant, Encoding.UTF8.GetString((byte[])retry.BasicProperties.Headers![key]!));
        }
    }

    [Theory]
    [InlineData(false, null, null, null)]
    [InlineData(false, null, null, "gzip")]
    [InlineData(true, null, null, null)]
    [InlineData(true, "invoice.created", "brighter-correlation", "gzip")]
    [InlineData(false, "invoice.created", null, "gzip", 1)]
    [InlineData(true, "invoice.created", null, "gzip", 1)]
    public async Task When_retrying_an_external_message_should_preserve_its_wire_metadata(
        bool useOutbox, string? amqpType, string? brighterCorrelation, string? contentEncoding, int delaySeconds = 0)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        await using var database = new SqliteConnection();
        if (useOutbox)
            connection.UseRequeueOutbox(await OpenRetryOutboxAsync(database, binaryStorage: false), _topic);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var properties = new BasicProperties();
        properties.MessageId = "invoice-42";
        properties.ContentType = "application/json";
        properties.ContentEncoding = contentEncoding;
        properties.Type = amqpType;
        if (contentEncoding != null)
        {
            properties.Priority = 8;
            properties.AppId = "billing";
        }
        properties.CorrelationId = "amqp-correlation";
        byte[] opaque = [0xff, 0x80];
        properties.Headers = new Dictionary<string, object> { ["opaque"] = opaque, ["null-field"] = null!, ["label"] = "invoice" };
        var eventTime = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(5)).AddTicks(7891234);
        properties.Headers[HeaderNames.CLOUD_EVENTS_TIME] = eventTime.ToString("O");
        if (brighterCorrelation != null)
            properties.Headers["CorrelationId"] = brighterCorrelation;
        var payload = Encoding.UTF8.GetBytes("{\"value\":1}");
        if (contentEncoding == "gzip")
        {
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
                gzip.Write(payload);
            payload = compressed.ToArray();
        }
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, payload);

        //Act
        await using (var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Create, loggerFactory: NullLoggerFactory.Instance))
        {
            var received = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
            Assert.True(received.DeliveryTag > 0);
            Assert.Equal(eventTime, received.Header.TimeStamp);
            Assert.Equal(payload, received.Body.ToByteArray());
            Assert.Equal("application/json", received.Body.ContentType?.MediaType);
            Assert.Equal("invoice", received.Header.Bag["label"]);
            Assert.Equal(brighterCorrelation ?? properties.CorrelationId, received.Header.CorrelationId?.Value);
            Assert.True(await consumer.RequeueAsync(received, TimeSpan.FromSeconds(delaySeconds)));
            var redelivered = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(eventTime, redelivered.Header.TimeStamp);
        }

        //Assert
        var retry = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
        Assert.NotNull(retry);
        Assert.Equal(payload, retry.Body.ToArray());
        Assert.Equal(amqpType, retry.BasicProperties.Type);
        Assert.Equal("application/json", retry.BasicProperties.ContentType);
        Assert.Equal(contentEncoding, retry.BasicProperties.ContentEncoding);
        Assert.Equal(properties.AppId, retry.BasicProperties.AppId);
        Assert.Equal(properties.IsPriorityPresent(), retry.BasicProperties.IsPriorityPresent());
        Assert.Equal(properties.Priority, retry.BasicProperties.Priority);
        Assert.Equal(eventTime.ToUnixTimeSeconds(), retry.BasicProperties.Timestamp.UnixTime);
        Assert.Equal(properties.CorrelationId, retry.BasicProperties.CorrelationId);
        Assert.Equal(opaque, Assert.IsType<byte[]>(retry.BasicProperties.Headers!["opaque"]));
        Assert.Null(retry.BasicProperties.Headers["null-field"]);
        if (brighterCorrelation != null)
            Assert.Equal(brighterCorrelation, Encoding.UTF8.GetString((byte[])retry.BasicProperties.Headers["CorrelationId"]!));
    }

    [Fact]
    public async Task When_an_outbox_retry_has_no_stable_id_should_stop_the_pump_and_release_the_original()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        var outbox = new InMemoryOutbox(TimeProvider.System);
        connection.UseRequeueOutbox(outbox, _topic);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var body = DeferredPump.CommandBody();
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, new BasicProperties(), body);
        await using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Assume, loggerFactory: NullLoggerFactory.Instance);
        var channel = DeferredPump.CreateRecordingChannelAsync(_queueName, _topic, consumer);
        var pump = DeferredPump.CreateProactor(channel, requeueCount: 2, timeOut: TimeSpan.FromMilliseconds(50));

        //Act
        var running = Task.Run(pump.Run);
        try
        {
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            channel.Stop(_topic);
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }

        //Assert
        var original = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
        Assert.NotNull(original);
        Assert.Equal(body, original.Body.ToArray());
        Assert.Empty(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext()));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task When_a_quorum_retry_route_is_unavailable_should_keep_the_original_until_recovery(bool stopDuringOutage, bool useGlobalScheduler)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        var stage = _exchangeName + ".0";
        var binding = string.Concat(Enumerable.Repeat("*.", 15)) + "1.#";
        await using var admin = await _broker.CreateChannelAsync();
        await using (var setup = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, queueType: QueueType.Quorum, loggerFactory: NullLoggerFactory.Instance))
            await setup.PurgeAsync();
        await admin.QueueUnbindAsync(stage, stage, binding, null);
        var original = new DefaultMessageBuilder().SetTopic(_topic).SetBody(DeferredPump.CommandBody()).Build();
        await using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        await producer.SendAsync(original);
        var consumingConnection = CreateConnection(ExchangeType.Direct);
        consumingConnection.RequeueTopologyPrefix = _exchangeName;
        if (useGlobalScheduler)
            consumingConnection.RequeueScheduler = RequeueSchedulerMode.Global;
        await using var consumer = new RmqMessageConsumer(consumingConnection, _queueName, _topic, isDurable: true,
            makeChannels: OnMissingChannel.Assume, scheduler: useGlobalScheduler ? producer : null, loggerFactory: NullLoggerFactory.Instance);
        var channel = DeferredPump.CreateRecordingChannelAsync(_queueName, _topic, consumer);
        var pump = DeferredPump.CreateProactor(channel, requeueCount: 2, timeOut: TimeSpan.FromMilliseconds(50));
        pump.RequeueDelay = TimeSpan.FromSeconds(1);
        pump.DontAckDelay = TimeSpan.FromMilliseconds(15);
        var running = Task.Run(pump.Run);
        var key = DeferredPump.KeyOf(original);

        try
        {
            //Act
            Assert.True(SpinWait.SpinUntil(() => DeferredPump.GetRequeueCount(key) >= 24, TimeSpan.FromSeconds(10)));
            Assert.Equal(1, DeferredPump.GetDispatchCount(key));
            if (!stopDuringOutage)
            {
                await admin.QueueBindAsync(stage, stage, binding);
                Assert.True(SpinWait.SpinUntil(() => DeferredPump.GetDispatchCount(key) == 2, TimeSpan.FromSeconds(10)));
            }
        }
        finally
        {
            channel.Stop(_topic);
            await running.WaitAsync(TimeSpan.FromSeconds(10));
        }

        //Assert
        if (stopDuringOutage)
        {
            var retained = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
            Assert.NotNull(retained);
            Assert.Equal(original.Id.Value, retained.BasicProperties.MessageId);
            Assert.Equal(original.Body.ToByteArray(), retained.Body.ToArray());
        }
        else
        {
            Assert.Equal(new[] { 0, 1 }, DeferredPump.GetHandledCountLog(key));
            Assert.Null(await admin.BasicGetAsync(_queueName.Value, autoAck: true));
        }
    }

    [Fact]
    public async Task When_an_insert_loses_a_race_should_publish_the_stored_delay()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        _privateTopology = true;
        connection.RequeueTopologyPrefix = _exchangeName;
        var outbox = new ContendedRetryOutbox();
        connection.UseRequeueOutbox(outbox, _topic);
        await using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        await admin.ExchangeDeclareAsync($"{_exchangeName}.0", ExchangeType.Topic, durable: true);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();
        await Assert.ThrowsAsync<RabbitMQ.Client.Exceptions.PublishReturnException>(async () => await producer.RequeueAsync(original, _queueName, TimeSpan.FromSeconds(1)));

        //Act - the other writer observed a miss just before the first writer committed.
        outbox.MissNextRead = true;
        await Assert.ThrowsAsync<RabbitMQ.Client.Exceptions.PublishReturnException>(async () => await producer.RequeueAsync(original, _queueName, TimeSpan.Zero));

        //Assert
        Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext()));
        Assert.Equal(0u, await admin.MessageCountAsync(_queueName.Value));
    }

    [Fact]
    public async Task When_the_delivery_channel_closes_should_leave_recovery_to_the_broker()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var properties = new BasicProperties();
        properties.MessageId = "delivery";
        properties.Type = "text/plain";
        properties.ContentType = "text/plain";
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, new byte[] { 1 });
        await using var consumer = new InterruptedDeliveryConsumer(connection, _queueName, _topic);
        var original = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(original.IsEmpty);

        //Act
        await consumer.CloseDeliveryChannelAsync();
        await Assert.ThrowsAsync<ChannelFailureException>(async () => await consumer.RequeueAsync(original, TimeSpan.Zero));
        await Assert.ThrowsAsync<ChannelFailureException>(async () => await consumer.NackAsync(original));

        //Assert
        await Assert.ThrowsAsync<RabbitMQ.Client.Exceptions.OperationInterruptedException>(async () => await admin.ExchangeDeclarePassiveAsync(_exchangeName));
        var redelivery = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.True(redelivery.Redelivered);
        await Assert.ThrowsAsync<ChannelFailureException>(async () => await consumer.AcknowledgeAsync(original));
        await Assert.ThrowsAsync<ChannelFailureException>(async () => await consumer.RejectAsync(original));
        await Assert.ThrowsAsync<ChannelFailureException>(async () => await consumer.RequeueAsync(original, TimeSpan.Zero));
        await consumer.AcknowledgeAsync(redelivery);
    }

    [Theory]
    [InlineData("amqp-id", "cloudEvents_id", true)]
    [InlineData("amqp-id", "cloudEvents:id", true)]
    [InlineData("amqp-id", "cloudEvents_id", false)]
    [InlineData("amqp-id", "cloudEvents:id", false)]
    [InlineData("amqp-id", "cloudEvents:id", true, true)]
    [InlineData("amqp-id", "cloudEvents_id", true, true)]
    [InlineData(null, "cloudEvents_id", true)]
    [InlineData(null, "cloudEvents:id", true)]
    [InlineData(null, null, true)]
    [InlineData(null, null, false)]
    public async Task When_an_external_delivery_needs_a_retry_should_require_a_stable_id_only_for_outbox_storage(
        string? amqpId, string? eventIdHeader, bool useOutbox, bool otherHeaderHasAmqpId = false)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        var outbox = new InMemoryOutbox(TimeProvider.System);
        if (useOutbox)
            connection.UseRequeueOutbox(outbox, _topic);
        await using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        await consumer.PurgeAsync();
        await using var admin = await _broker.CreateChannelAsync();
        var properties = new BasicProperties();
        properties.Type = "text/plain";
        properties.ContentType = "text/plain";
        properties.MessageId = amqpId;
        if (eventIdHeader != null)
            properties.Headers = new Dictionary<string, object> { [eventIdHeader] = "external-event" };
        if (otherHeaderHasAmqpId)
            properties.Headers![eventIdHeader == "cloudEvents:id" ? "cloudEvents_id" : "cloudEvents:id"] = amqpId!;
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, new byte[] { 1 });
        var received = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);

        //Act
        if (useOutbox && amqpId == null && eventIdHeader == null)
        {
            await Assert.ThrowsAsync<ConfigurationException>(() => consumer.RequeueAsync(received, TimeSpan.Zero));
            Assert.Empty(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext()));
            await consumer.NackAsync(received);
            var redelivered = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
            Assert.True(redelivered.Redelivered);
            await consumer.AcknowledgeAsync(redelivered);
            return;
        }

        if (amqpId != null || eventIdHeader != null)
            Assert.Equal(amqpId ?? "external-event", received.Id.Value);
        Assert.True(await consumer.RequeueAsync(received, TimeSpan.Zero));

        //Assert
        var retry = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(retry.IsEmpty);
        Assert.Equal(received.Id.Value, retry.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.NotEqual(received.Id, retry.Id);
        var eventId = eventIdHeader == null ? received.Id.Value : "external-event";
        Assert.Equal(eventId, retry.Header.Bag["cloudEvents:id"]);
        Assert.Equal(eventId, retry.Header.Bag["cloudEvents_id"]);

        Assert.True(await consumer.RequeueAsync(retry, TimeSpan.Zero));
        var next = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.NotEqual(retry.Id, next.Id);
        Assert.Equal(received.Id.Value, next.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.Equal(eventId, next.Header.Bag["cloudEvents:id"]);
        Assert.Equal(eventId, next.Header.Bag["cloudEvents_id"]);
        await consumer.AcknowledgeAsync(next);
    }

    [Theory]
    [InlineData(QueueType.Classic, ExchangeType.Direct, 3)]
    [InlineData(QueueType.Classic, ExchangeType.Direct, 0)]
    [InlineData(QueueType.Classic, ExchangeType.Topic, 3)]
    [InlineData(QueueType.Classic, ExchangeType.Fanout, 3)]
    [InlineData(QueueType.Quorum, ExchangeType.Direct, 3)]
    [InlineData(QueueType.Quorum, ExchangeType.Topic, 3)]
    [InlineData(QueueType.Quorum, ExchangeType.Fanout, 3)]
    public async Task When_requeuing_with_native_delay_should_redeliver_only_to_the_original_queue(
        QueueType queueType, string exchangeType, int delaySeconds)
    {
        //Arrange
        await using var consumer = new RmqMessageConsumer(
connection: CreateConnection(exchangeType), queueName: _queueName, routingKey: _topic, isDurable: true, queueType: queueType, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await using var otherConsumer = new RmqMessageConsumer(
connection: CreateConnection(exchangeType), queueName: _otherQueueName, routingKey: OtherRoutingKey(exchangeType), isDurable: true, queueType: queueType, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await using var producer = new RmqMessageProducer(connection: CreateConnection(exchangeType), loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await consumer.PurgeAsync();
        await otherConsumer.PurgeAsync();

        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();
        message.Header.Bag["CC"] = new List<object> { _otherQueueName.Value };
        await producer.SendAsync(message);
        var received = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);
        var otherReceived = Assert.Single(await otherConsumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(otherReceived.IsEmpty);
        await otherConsumer.AcknowledgeAsync(otherReceived);
        received.Header.Bag["BCC"] = new List<object> { _otherQueueName.Value };
        var delay = TimeSpan.FromSeconds(delaySeconds);

        //Act
        var elapsed = Stopwatch.StartNew();
        Assert.True(await consumer.RequeueAsync(received, delay));

        //Assert
        if (delay > TimeSpan.Zero)
        {
            var beforeDelay = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(1)));
            Assert.True(beforeDelay.IsEmpty);
        }

        var redelivered = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(redelivered.IsEmpty);
        Assert.False(redelivered.Header.Bag.ContainsKey("CC"));
        Assert.True(received.Header.Bag.ContainsKey("CC"));
        Assert.True(received.Header.Bag.ContainsKey("BCC"));
        Assert.True(elapsed.Elapsed >= delay, $"Redelivered after {elapsed.Elapsed}, before {delay} elapsed.");
        new RmqMessageAssertion().Assert(message, redelivered);
        redelivered.Header.UpdateHandledCount();
        Assert.True(await consumer.RequeueAsync(redelivered, TimeSpan.FromSeconds(1)));
        var repeated = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        message.Header.UpdateHandledCount();
        new RmqMessageAssertion().Assert(message, repeated);
        Assert.Equal(message.Id.Value, repeated.Header.Bag["cloudEvents:id"]);
        await consumer.AcknowledgeAsync(repeated);

        var otherRetry = Assert.Single(await otherConsumer.ReceiveAsync(TimeSpan.FromMilliseconds(500)));
        Assert.True(otherRetry.IsEmpty);
    }

    [Fact]
    public async Task When_sending_with_delay_without_a_scheduler_should_reject_configuration()
    {
        //Arrange
        await using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct), loggerFactory: NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var error = await Record.ExceptionAsync(() => producer.SendWithDelayAsync(message, TimeSpan.FromSeconds(1)));

        //Assert
        Assert.IsType<ConfigurationException>(error);
    }

    [Theory]
    [InlineData(QueueType.Classic, ExchangeType.Direct)]
    [InlineData(QueueType.Classic, ExchangeType.Topic)]
    [InlineData(QueueType.Classic, ExchangeType.Fanout)]
    [InlineData(QueueType.Quorum, ExchangeType.Direct)]
    [InlineData(QueueType.Quorum, ExchangeType.Topic)]
    [InlineData(QueueType.Quorum, ExchangeType.Fanout)]
    public async Task When_reusing_native_exchange_settings_should_allow_producer_and_consumer_to_connect(
        QueueType queueType, string exchangeType)
    {
        //Arrange
        var connection = CreateConnection(exchangeType);
        await using var consumer = new RmqMessageConsumer(
connection: connection, queueName: _queueName, routingKey: _topic, isDurable: true, queueType: queueType, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await using var producer = new RmqMessageProducer(connection: connection, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var exception = await Record.ExceptionAsync(async () =>
        {
            await consumer.PurgeAsync();
            await producer.SendAsync(message);
        });

        //Assert
        Assert.Null(exception);
        Assert.Equal(exchangeType, connection.Exchange!.Type);
        var received = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);
        new RmqMessageAssertion().Assert(message, received);
        await consumer.AcknowledgeAsync(received);
    }

    [Theory]
    [InlineData(OnMissingChannel.Validate)]
    [InlineData(OnMissingChannel.Assume)]
    public async Task When_using_preprovisioned_retry_topology_should_honor_native_delay(OnMissingChannel makeChannels)
    {
        //Arrange
        await using (var setup = new RmqMessageConsumer(connection: CreateConnection(ExchangeType.Direct), queueName: _queueName, routingKey: _topic, isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance))
        {
            await setup.PurgeAsync();
        }
        await using var consumer = new RmqMessageConsumer(connection: CreateConnection(ExchangeType.Direct), queueName: _queueName, routingKey: _topic, isDurable: true, makeChannels: makeChannels, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await using var producer = new RmqMessageProducer(connection: CreateConnection(ExchangeType.Direct), loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();
        await producer.SendAsync(message);
        var received = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);

        //Act
        Assert.True(await consumer.RequeueAsync(received, TimeSpan.FromSeconds(3)));

        //Assert
        Assert.True(Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(1))).IsEmpty);
        var redelivered = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(redelivered.IsEmpty);
        new RmqMessageAssertion().Assert(message, redelivered);
        await consumer.AcknowledgeAsync(redelivered);
    }

    [Theory]
    [InlineData(OnMissingChannel.Validate)]
    [InlineData(OnMissingChannel.Assume)]
    public async Task When_retry_topology_is_missing_should_not_create_it_without_permission(OnMissingChannel makeChannels)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        _privateTopology = true;
        connection.RequeueTopologyPrefix = _exchangeName;
        await using (var setup = new RmqMessageConsumer(connection: connection, queueName: _queueName, routingKey: _topic, isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance))
        {
            await setup.PurgeAsync();
        }
        await using var inspection = await _broker.CreateChannelAsync();
        await inspection.ExchangeDeleteAsync($"{_exchangeName}.delivery");
        await using var consumer = new RmqMessageConsumer(connection: connection, queueName: _queueName, routingKey: _topic, isDurable: true, makeChannels: makeChannels, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        //Act
        var exception = await Record.ExceptionAsync(async () => await consumer.ReceiveAsync(TimeSpan.FromMilliseconds(100)));

        //Assert
        if (makeChannels == OnMissingChannel.Validate)
            Assert.IsType<ChannelFailureException>(exception);
        else
            Assert.Null(exception);
        await Assert.ThrowsAsync<RabbitMQ.Client.Exceptions.OperationInterruptedException>(async () =>
            await inspection.ExchangeDeclarePassiveAsync($"{_exchangeName}.delivery"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65535001)]
    public async Task When_delay_is_outside_the_supported_range_should_reject_it(int milliseconds)
    {
        //Arrange
        await using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct), loggerFactory: NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var error = await Record.ExceptionAsync(() => producer.RequeueAsync(message, _queueName, TimeSpan.FromMilliseconds(milliseconds)));

        //Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_a_retry_is_returned_should_keep_it_for_queue_targeted_outbox_replay(bool binaryStorage)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Fanout);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        var replayTopic = new RoutingKey("accounting-retry");
        await using var database = new SqliteConnection();
        var outbox = await OpenRetryOutboxAsync(database, binaryStorage);
        connection.UseRequeueOutbox(outbox, replayTopic);
        var context = new RequestContext();
        var original = new DefaultMessageBuilder().SetTopic(_topic).SetBody([0, 255, 128, 1]).Build();
        original.Header.UpdateHandledCount();
        original.Header.Bag["cloudEvents_id"] = "event-for-replay";
        original.Header.Bag["attempt-limit"] = ushort.MaxValue;
        original.Header.Bag["attachment"] = new BinaryTableValue([0, 255, 128]);
        original.Header.Bag["audit"] = new Dictionary<string, object>
        {
            ["attachments"] = new List<object> { new byte[] { 0, 255, 128 }, (long)int.MaxValue + 1 },
            ["queued-at"] = new AmqpTimestamp(123456789)
        };
        await using var admin = await _broker.CreateChannelAsync();
        await admin.ExchangeDeclareAsync($"{_exchangeName}.0", ExchangeType.Topic, durable: true);
        using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        using var registry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            [replayTopic] = new RmqMessageProducer(connection, new RmqPublication { Topic = replayTopic }, loggerFactory: NullLoggerFactory.Instance)
        });
        using var mappers = new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => throw new InvalidOperationException()), null);
        using var mediator = new OutboxProducerMediator<Message, DbTransaction>(
            registry, new ResiliencePipelineRegistry<string>().AddBrighterDefault(), mappers,
            new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(), null,
            new FindPublicationByPublicationTopicOrRequestType(), NullLoggerFactory.Instance, outbox);

        //Act
        var error = await Record.ExceptionAsync(() => producer.RequeueAsync(original, _queueName, TimeSpan.FromTicks(1)));
        Assert.IsType<RabbitMQ.Client.Exceptions.PublishReturnException>(error);
        var pending = Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, context));
        Assert.Equal(_topic, pending.Header.Topic);
        Assert.Equal(replayTopic.Value, pending.Header.Bag[Message.ProducerTopicHeaderName]);
        Assert.NotEqual(original.Id, pending.Id);
        Assert.False(original.Header.Bag.ContainsKey(Message.ProducerTopicHeaderName));

        await using var target = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        await using var other = new RmqMessageConsumer(connection, _otherQueueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        await target.PurgeAsync();
        await other.PurgeAsync();
        var clock = Stopwatch.StartNew();
        var sweeper = new OutboxSweeper(TimeSpan.Zero, mediator, new InMemoryRequestContextFactory());
        await sweeper.SweepAsync();

        //Assert
        var delivered = Assert.Single(await target.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.False(delivered.IsEmpty);
        Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(1));
        Assert.Equal(original.Id.Value, delivered.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.Equal("event-for-replay", delivered.Header.Bag["cloudEvents:id"]);
        Assert.Equal("event-for-replay", delivered.Header.Bag["cloudEvents_id"]);
        new RmqMessageAssertion().Assert(original, delivered);
        Assert.Equal(original.Body.Memory.ToArray(), delivered.Body.Memory.ToArray());
        Assert.Equal(ushort.MaxValue, Assert.IsType<ushort>(delivered.Header.Bag["attempt-limit"]));
        Assert.Equal(new byte[] { 0, 255, 128 }, Assert.IsType<BinaryTableValue>(delivered.Header.Bag["attachment"]).Bytes);
        var audit = Assert.IsAssignableFrom<IDictionary<string, object>>(delivered.Header.Bag["audit"]);
        var attachments = Assert.IsAssignableFrom<System.Collections.IList>(audit["attachments"]);
        Assert.Equal(new byte[] { 0, 255, 128 }, Assert.IsType<byte[]>(attachments[0]));
        Assert.Equal((long)int.MaxValue + 1, Assert.IsType<long>(attachments[1]));
        Assert.Equal(123456789L, Assert.IsType<AmqpTimestamp>(audit["queued-at"]).UnixTime);
        await target.AcknowledgeAsync(delivered);
        Assert.True(Assert.Single(await other.ReceiveAsync(TimeSpan.FromMilliseconds(300))).IsEmpty);
        Assert.Empty(outbox.OutstandingMessages(TimeSpan.Zero, context));
    }

    [Fact]
    public async Task When_a_short_retry_follows_a_long_retry_should_deliver_the_short_retry_first()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        await using var target = new RmqMessageConsumer(connection: connection, queueName: _queueName, routingKey: _topic, isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await using var producer = new RmqMessageProducer(connection: connection, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await target.PurgeAsync();
        var first = new DefaultMessageBuilder().SetTopic(_topic).Build();
        var second = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        await producer.RequeueAsync(first, _queueName, TimeSpan.FromSeconds(4));
        var elapsed = Stopwatch.StartNew();
        await producer.RequeueAsync(second, _queueName, TimeSpan.FromTicks(1));

        //Assert
        var shortRetry = Assert.Single(await target.ReceiveAsync(TimeSpan.FromSeconds(8)));
        Assert.Equal(second.Id.Value, shortRetry.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.True(elapsed.Elapsed >= TimeSpan.FromSeconds(1));
        await target.AcknowledgeAsync(shortRetry);
        var longRetry = Assert.Single(await target.ReceiveAsync(TimeSpan.FromSeconds(8)));
        Assert.Equal(first.Id.Value, longRetry.Header.Bag[Message.OriginalMessageIdHeaderName]);
        await target.AcknowledgeAsync(longRetry);
    }

    [Fact]
    public async Task When_the_delay_is_at_the_limit_should_route_to_the_highest_waiting_queue()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        await using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        await consumer.PurgeAsync();
        await using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        await producer.RequeueAsync(original, _queueName, TimeSpan.FromSeconds(65535));

        //Assert
        await using var admin = await _broker.CreateChannelAsync();
        Assert.Equal(1u, await admin.MessageCountAsync($"{_exchangeName}.15"));
    }

    [Fact]
    public void When_global_scheduler_lacks_the_requeue_capability_should_reject_configuration()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        using var scheduler = new Classic.ConformanceHarnessMessageScheduler(_ => null);
        var factory = new RmqMessageConsumerFactory(connection, NullLoggerFactory.Instance, scheduler)
        {
            Publication = new RmqPublication { RequeueScheduler = RequeueSchedulerMode.Global }
        };
        var subscription = new RmqSubscription(new SubscriptionName("missing-scheduler"), _queueName, _topic,
            requestType: typeof(Command), messagePumpType: MessagePumpType.Proactor, makeChannels: OnMissingChannel.Assume);

        //Act
        var error = Record.Exception(() => factory.CreateAsync(subscription));

        //Assert
        Assert.Contains(nameof(IAmAMessageRequeueSchedulerAsync), Assert.IsType<ConfigurationException>(error).Message);
    }

    private static async Task<SqliteOutbox> OpenRetryOutboxAsync(SqliteConnection database, bool binaryStorage)
    {
        database.ConnectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
        await database.OpenAsync();
        await using var schema = database.CreateCommand();
        schema.CommandText = SqliteOutboxBuilder.GetDDL("Retries", hasBinaryMessagePayload: binaryStorage);
        await schema.ExecuteNonQueryAsync();
        return new SqliteOutbox(new RelationalDatabaseConfiguration(
            database.ConnectionString, outBoxTableName: "Retries", binaryMessagePayload: binaryStorage), NullLogger<SqliteOutbox>.Instance);
    }

    private RmqMessagingGatewayConnection CreateConnection(string exchangeType) => new()
    {
        AmpqUri = new AmqpUriSpecification(s_brokerUri),
        Exchange = new Exchange(_exchangeName, exchangeType, durable: true, supportDelay: true)
    };

    private RoutingKey OtherRoutingKey(string exchangeType) => exchangeType switch
    {
        ExchangeType.Topic => new RoutingKey("#"),
        ExchangeType.Fanout => new RoutingKey("another.topic"),
        _ => _topic
    };

    public async Task DisposeAsync()
    {
        if (_broker == null)
            return;

        await using (_broker)
        {
            await using var channel = await _broker.CreateChannelAsync();
            await channel.QueueDeleteAsync(_queueName.Value);
            await channel.QueueDeleteAsync(_otherQueueName.Value);
            await channel.ExchangeDeleteAsync(_exchangeName);
            if (_privateTopology)
            {
                await channel.ExchangeDeleteAsync($"{_exchangeName}.delivery");
                for (var level = 0; level < 16; level++)
                {
                    var stage = $"{_exchangeName}.{level}";
                    await channel.QueueDeleteAsync(stage);
                    await channel.ExchangeDeleteAsync(stage);
                }
            }
        }
    }
}
