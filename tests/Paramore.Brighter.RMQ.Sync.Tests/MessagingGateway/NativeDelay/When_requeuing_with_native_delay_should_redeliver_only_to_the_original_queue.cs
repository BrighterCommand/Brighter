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
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Transactions;
using System;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using Paramore.Brighter.RMQ.Sync.Tests.TestDoubles;
using Polly.Registry;
using RabbitMQ.Client;
using DeferredPump = Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway.NativeClassic.ConformanceDeferredPump;
using Xunit;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway.NativeDelay;

[Trait("Category", "RMQNativeDelay")]
[Collection("RMQNativeDelay")]
public class RmqNativeDelayTests : IDisposable
{
    private static readonly Uri s_brokerUri = new(
        Environment.GetEnvironmentVariable("RMQ_NATIVE_DELAY_URI") ?? "amqp://guest:guest@localhost:5673/%2f");
    private bool _privateTopology;
    private readonly string _exchangeName = $"brighter.native-delay.{Guid.NewGuid():N}";
    private readonly ChannelName _queueName = new(Guid.NewGuid().ToString());
    private readonly ChannelName _otherQueueName = new(Guid.NewGuid().ToString());
    private readonly RoutingKey _topic = new("native.delay.original");
    private readonly IConnection _broker = new ConnectionFactory { Uri = s_brokerUri }.CreateConnection();

    [Fact]
    public void When_a_producer_retries_messages_with_sources_in_the_bag_should_store_each_source()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        var outbox = new InMemoryOutbox(TimeProvider.System);
        connection.UseRequeueOutbox(outbox, _topic);
        using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act - the missing destination leaves each record available for replay.
        foreach (var tenant in new[] { "A", "B" })
        {
            var message = new Message(original.Header.Copy(), new MessageBody(tenant));
            message.Header.Bag["cloudEvents:source"] = "urn:tenant:" + tenant;
            Assert.Throws<ChannelFailureException>(() => producer.Requeue(message, _queueName, TimeSpan.Zero));
        }

        //Assert
        var records = outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext());
        Assert.Equal(new[] { "urn:tenant:A", "urn:tenant:B" }, records.Select(row => row.Header.Source.ToString()).OrderBy(source => source));
    }

    [Theory]
    [InlineData("cloudEvents:source", "cloudEvents:id")]
    [InlineData("cloudEvents_source", "cloudEvents_id")]
    public void When_sources_share_an_event_id_should_retry_each_payload(string sourceHeader, string idHeader)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.UseRequeueOutbox(new InMemoryOutbox(TimeProvider.System), _topic);
        using var admin = _broker.CreateModel();
        admin.QueueDeclare(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        foreach (var tenant in new[] { "A", "B" })
        {
            var properties = admin.CreateBasicProperties();
            properties.ContentType = properties.Type = "text/plain";
            properties.Headers = new Dictionary<string, object> { [sourceHeader] = "urn:tenant:" + tenant, [idHeader] = "shared-id" };
            admin.BasicPublish(string.Empty, _queueName.Value, false, properties, Encoding.UTF8.GetBytes(tenant));
        }

        //Act
        using (var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Assume, loggerFactory: NullLoggerFactory.Instance))
        {
            foreach (var tenant in new[] { "A", "B" })
            {
                var received = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
                Assert.Equal("urn:tenant:" + tenant, received.Header.Source.ToString());
                Assert.True(consumer.Requeue(received, TimeSpan.Zero));
            }
        }

        //Assert
        var retryIds = new HashSet<string>();
        foreach (var tenant in new[] { "A", "B" })
        {
            var retry = admin.BasicGet(_queueName.Value, autoAck: true);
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
    public void When_retrying_an_external_message_should_preserve_its_wire_metadata(
        bool useOutbox, string? amqpType, string? brighterCorrelation, string? contentEncoding, int delaySeconds = 0)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        if (useOutbox)
            connection.UseRequeueOutbox(new InMemoryOutbox(TimeProvider.System), _topic);
        using var admin = _broker.CreateModel();
        admin.QueueDeclare(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var properties = admin.CreateBasicProperties();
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
        admin.BasicPublish(string.Empty, _queueName.Value, false, properties, payload);

        //Act
        using (var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Create, loggerFactory: NullLoggerFactory.Instance))
        {
            var received = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
            Assert.True(received.DeliveryTag > 0);
            Assert.Equal(eventTime, received.Header.TimeStamp);
            Assert.Equal(payload, received.Body.ToByteArray());
            Assert.Equal("application/json", received.Body.ContentType?.MediaType);
            Assert.Equal("invoice", received.Header.Bag["label"]);
            Assert.Equal(brighterCorrelation ?? properties.CorrelationId, received.Header.CorrelationId?.Value);
            Assert.True(consumer.Requeue(received, TimeSpan.FromSeconds(delaySeconds)));
            var redelivered = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
            Assert.Equal(eventTime, redelivered.Header.TimeStamp);
        }

        //Assert
        var retry = admin.BasicGet(_queueName.Value, autoAck: true);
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
        using var admin = _broker.CreateModel();
        admin.QueueDeclare(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var body = DeferredPump.CommandBody();
        admin.BasicPublish(string.Empty, _queueName.Value, false, admin.CreateBasicProperties(), body);
        using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Assume, loggerFactory: NullLoggerFactory.Instance);
        var channel = DeferredPump.CreateRecordingChannel(_queueName, _topic, consumer);
        var pump = DeferredPump.CreateReactor(channel, requeueCount: 2, timeOut: TimeSpan.FromMilliseconds(50));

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
        var original = admin.BasicGet(_queueName.Value, autoAck: true);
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
        using var admin = _broker.CreateModel();
        using (var setup = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance) { QueueType = QueueType.Quorum })
            setup.Purge();
        admin.QueueUnbind(stage, stage, binding, null);
        var original = new DefaultMessageBuilder().SetTopic(_topic).SetBody(DeferredPump.CommandBody()).Build();
        using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        producer.Send(original);
        var consumingConnection = CreateConnection(ExchangeType.Direct);
        consumingConnection.RequeueTopologyPrefix = _exchangeName;
        if (useGlobalScheduler)
            consumingConnection.RequeueScheduler = RequeueSchedulerMode.Global;
        using var consumer = new RmqMessageConsumer(consumingConnection, _queueName, _topic, isDurable: true,
            makeChannels: OnMissingChannel.Assume, scheduler: useGlobalScheduler ? producer : null, loggerFactory: NullLoggerFactory.Instance);
        var channel = DeferredPump.CreateRecordingChannel(_queueName, _topic, consumer);
        var pump = DeferredPump.CreateReactor(channel, requeueCount: 2, timeOut: TimeSpan.FromMilliseconds(50));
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
                admin.QueueBind(stage, stage, binding);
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
            var retained = admin.BasicGet(_queueName.Value, autoAck: true);
            Assert.NotNull(retained);
            Assert.Equal(original.Id.Value, retained.BasicProperties.MessageId);
            Assert.Equal(original.Body.ToByteArray(), retained.Body.ToArray());
        }
        else
        {
            Assert.Equal(new[] { 0, 1 }, DeferredPump.GetHandledCountLog(key));
            Assert.Null(admin.BasicGet(_queueName.Value, autoAck: true));
        }
    }

    [Fact]
    public void When_an_insert_loses_a_race_should_publish_the_stored_delay()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        _privateTopology = true;
        connection.RequeueTopologyPrefix = _exchangeName;
        var outbox = new ContendedRetryOutbox();
        connection.UseRequeueOutbox(outbox, _topic);
        using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        using var admin = _broker.CreateModel();
        admin.QueueDeclare(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        admin.ExchangeDeclare($"{_exchangeName}.0", ExchangeType.Topic, durable: true);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();
        Assert.Throws<ChannelFailureException>(() => producer.Requeue(original, _queueName, TimeSpan.FromSeconds(1)));

        //Act - the other writer observed a miss just before the first writer committed.
        outbox.MissNextRead = true;
        Assert.Throws<ChannelFailureException>(() => producer.Requeue(original, _queueName, TimeSpan.Zero));

        //Assert
        Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext()));
        Assert.Equal(0u, admin.MessageCount(_queueName.Value));
    }

    [Fact]
    public void When_the_delivery_channel_closes_should_leave_recovery_to_the_broker()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        using var admin = _broker.CreateModel();
        admin.QueueDeclare(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var properties = admin.CreateBasicProperties();
        properties.MessageId = "delivery";
        properties.Type = "text/plain";
        properties.ContentType = "text/plain";
        admin.BasicPublish(string.Empty, _queueName.Value, false, properties, new byte[] { 1 });
        using var consumer = new InterruptedDeliveryConsumer(connection, _queueName, _topic);
        var original = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(original.IsEmpty);

        //Act
        consumer.CloseDeliveryChannel();
        Assert.Throws<ChannelFailureException>(() => consumer.Requeue(original, TimeSpan.Zero));
        Assert.Throws<ChannelFailureException>(() => consumer.Nack(original));

        //Assert
        Assert.Throws<RabbitMQ.Client.Exceptions.OperationInterruptedException>(() => admin.ExchangeDeclarePassive(_exchangeName));
        var redelivery = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.True(redelivery.Redelivered);
        Assert.Throws<ChannelFailureException>(() => consumer.Acknowledge(original));
        Assert.Throws<ChannelFailureException>(() => consumer.Reject(original));
        Assert.Throws<ChannelFailureException>(() => consumer.Requeue(original, TimeSpan.Zero));
        consumer.Acknowledge(redelivery);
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
    public void When_an_external_delivery_needs_a_retry_should_require_a_stable_id_only_for_outbox_storage(
        string? amqpId, string? eventIdHeader, bool useOutbox, bool otherHeaderHasAmqpId = false)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        var outbox = new InMemoryOutbox(TimeProvider.System);
        if (useOutbox)
            connection.UseRequeueOutbox(outbox, _topic);
        using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        consumer.Purge();
        using var admin = _broker.CreateModel();
        var properties = admin.CreateBasicProperties();
        properties.Type = "text/plain";
        properties.ContentType = "text/plain";
        properties.MessageId = amqpId;
        if (eventIdHeader != null)
            properties.Headers = new Dictionary<string, object> { [eventIdHeader] = "external-event" };
        if (otherHeaderHasAmqpId)
            properties.Headers![eventIdHeader == "cloudEvents:id" ? "cloudEvents_id" : "cloudEvents:id"] = amqpId!;
        admin.BasicPublish(string.Empty, _queueName.Value, false, properties, new byte[] { 1 });
        var received = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);

        //Act
        if (useOutbox && amqpId == null && eventIdHeader == null)
        {
            Assert.Throws<ConfigurationException>(() => consumer.Requeue(received, TimeSpan.Zero));
            Assert.Empty(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext()));
            consumer.Nack(received);
            var redelivered = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
            Assert.True(redelivered.Redelivered);
            consumer.Acknowledge(redelivered);
            return;
        }

        if (amqpId != null || eventIdHeader != null)
            Assert.Equal(amqpId ?? "external-event", received.Id.Value);
        Assert.True(consumer.Requeue(received, TimeSpan.Zero));

        //Assert
        var retry = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(retry.IsEmpty);
        Assert.Equal(received.Id.Value, retry.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.NotEqual(received.Id, retry.Id);
        var eventId = eventIdHeader == null ? received.Id.Value : "external-event";
        Assert.Equal(eventId, retry.Header.Bag["cloudEvents:id"]);
        Assert.Equal(eventId, retry.Header.Bag["cloudEvents_id"]);

        Assert.True(consumer.Requeue(retry, TimeSpan.Zero));
        var next = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.NotEqual(retry.Id, next.Id);
        Assert.Equal(received.Id.Value, next.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.Equal(eventId, next.Header.Bag["cloudEvents:id"]);
        Assert.Equal(eventId, next.Header.Bag["cloudEvents_id"]);
        consumer.Acknowledge(next);
    }

    [Theory]
    [InlineData(ExchangeType.Direct, QueueType.Classic, 3)]
    [InlineData(ExchangeType.Direct, QueueType.Classic, 0)]
    [InlineData(ExchangeType.Direct, QueueType.Quorum, 3)]
    [InlineData(ExchangeType.Topic, QueueType.Classic, 3)]
    [InlineData(ExchangeType.Fanout, QueueType.Quorum, 3)]
    public void When_requeuing_with_native_delay_should_redeliver_only_to_the_original_queue(
        string exchangeType, QueueType queueType, int delaySeconds)
    {
        //Arrange
        using var consumer = new RmqMessageConsumer(
connection: CreateConnection(exchangeType), queueName: _queueName, routingKey: _topic, isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance)
        { QueueType = queueType };
        using var otherConsumer = new RmqMessageConsumer(
connection: CreateConnection(exchangeType), queueName: _otherQueueName, routingKey: OtherRoutingKey(exchangeType), isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance)
        { QueueType = queueType };
        using var producer = new RmqMessageProducer(connection: CreateConnection(exchangeType), loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        consumer.Purge();
        otherConsumer.Purge();

        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();
        message.Header.Bag["CC"] = new List<object> { _otherQueueName.Value };
        producer.Send(message);
        var received = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);
        var otherReceived = Assert.Single(otherConsumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(otherReceived.IsEmpty);

        otherConsumer.Acknowledge(otherReceived);
        received.Header.Bag["BCC"] = new List<object> { _otherQueueName.Value };
        var delay = TimeSpan.FromSeconds(delaySeconds);

        //Act
        var elapsed = Stopwatch.StartNew();
        Assert.True(consumer.Requeue(received, delay));

        //Assert
        if (delay > TimeSpan.Zero)
        {
            var beforeDelay = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(1)));
            Assert.True(beforeDelay.IsEmpty);
        }

        var redelivered = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(redelivered.IsEmpty);
        Assert.False(redelivered.Header.Bag.ContainsKey("CC"));
        Assert.True(received.Header.Bag.ContainsKey("CC"));
        Assert.True(received.Header.Bag.ContainsKey("BCC"));
        Assert.True(elapsed.Elapsed >= delay, $"Redelivered after {elapsed.Elapsed}, before {delay} elapsed.");

        new RmqMessageAssertion().Assert(message, redelivered);
        redelivered.Header.UpdateHandledCount();
        Assert.True(consumer.Requeue(redelivered, TimeSpan.FromSeconds(1)));
        var repeated = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        message.Header.UpdateHandledCount();
        new RmqMessageAssertion().Assert(message, repeated);
        Assert.Equal(message.Id.Value, repeated.Header.Bag["cloudEvents:id"]);
        consumer.Acknowledge(repeated);

        var otherRetry = Assert.Single(otherConsumer.Receive(TimeSpan.FromMilliseconds(500)));
        Assert.True(otherRetry.IsEmpty);
    }

    [Fact]
    public async Task When_publishing_with_an_async_scheduler_should_forward_the_message_delay_and_token()
    {
        //Arrange
        var scheduler = new RecordingAsyncMessageScheduler();
        using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct), loggerFactory: NullLoggerFactory.Instance) { Scheduler = scheduler };
        using var cancellation = new CancellationTokenSource();
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();
        var delay = TimeSpan.FromSeconds(2);

        //Act
        await producer.SendWithDelayAsync(message, delay, cancellation.Token);

        //Assert
        Assert.Same(message, scheduler.Message);
        Assert.Equal(delay, scheduler.Delay);
        Assert.Equal(cancellation.Token, scheduler.CancellationToken);
    }

    [Fact]
    public void When_sending_with_delay_without_a_scheduler_should_reject_configuration()
    {
        //Arrange
        using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct), loggerFactory: NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var error = Record.Exception(() => producer.SendWithDelay(message, TimeSpan.FromSeconds(1)));

        //Assert
        Assert.IsType<ConfigurationException>(error);
    }

    [Theory]
    [InlineData(ExchangeType.Direct)]
    [InlineData(ExchangeType.Topic)]
    [InlineData(ExchangeType.Fanout)]
    public void When_reusing_native_exchange_settings_should_allow_producer_and_consumer_to_connect(
        string exchangeType)
    {
        //Arrange
        var connection = CreateConnection(exchangeType);
        using var consumer = new RmqMessageConsumer(
connection: connection, queueName: _queueName, routingKey: _topic, isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        using var producer = new RmqMessageProducer(connection: connection, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var exception = Record.Exception(() =>
        {
            consumer.Purge();
            producer.Send(message);
        });

        //Assert
        Assert.Null(exception);
        Assert.Equal(exchangeType, connection.Exchange!.Type);

        var received = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);
        new RmqMessageAssertion().Assert(message, received);
        consumer.Acknowledge(received);
    }

    [Theory]
    [InlineData(OnMissingChannel.Validate)]
    [InlineData(OnMissingChannel.Assume)]
    public void When_using_preprovisioned_retry_topology_should_honor_native_delay(OnMissingChannel makeChannels)
    {
        //Arrange
        using (var setup = new RmqMessageConsumer(connection: CreateConnection(ExchangeType.Direct), queueName: _queueName, routingKey: _topic, isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance))
        {
            setup.Purge();
        }
        using var consumer = new RmqMessageConsumer(connection: CreateConnection(ExchangeType.Direct), queueName: _queueName, routingKey: _topic, isDurable: true, makeChannels: makeChannels, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        using var producer = new RmqMessageProducer(connection: CreateConnection(ExchangeType.Direct), loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();
        producer.Send(message);
        var received = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(received.IsEmpty);

        //Act
        Assert.True(consumer.Requeue(received, TimeSpan.FromSeconds(3)));

        //Assert
        Assert.True(Assert.Single(consumer.Receive(TimeSpan.FromSeconds(1))).IsEmpty);
        var redelivered = Assert.Single(consumer.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(redelivered.IsEmpty);
        new RmqMessageAssertion().Assert(message, redelivered);
        consumer.Acknowledge(redelivered);
    }

    [Theory]
    [InlineData(OnMissingChannel.Validate)]
    [InlineData(OnMissingChannel.Assume)]
    public void When_retry_topology_is_missing_should_not_create_it_without_permission(OnMissingChannel makeChannels)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        _privateTopology = true;
        connection.RequeueTopologyPrefix = _exchangeName;
        using (var setup = new RmqMessageConsumer(connection: connection, queueName: _queueName, routingKey: _topic, isDurable: true, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance))
        {
            setup.Purge();
        }
        using var inspection = _broker.CreateModel();
        inspection.ExchangeDelete($"{_exchangeName}.delivery");
        using var consumer = new RmqMessageConsumer(connection: connection, queueName: _queueName, routingKey: _topic, isDurable: true, makeChannels: makeChannels, loggerFactory: Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        //Act
        var exception = Record.Exception(() => consumer.Receive(TimeSpan.FromMilliseconds(100)));

        //Assert
        if (makeChannels == OnMissingChannel.Validate)
            Assert.IsType<ChannelFailureException>(exception);
        else
            Assert.Null(exception);
        Assert.Throws<RabbitMQ.Client.Exceptions.OperationInterruptedException>(() =>
            inspection.ExchangeDeclarePassive($"{_exchangeName}.delivery"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65535001)]
    public void When_delay_is_outside_the_supported_range_should_reject_it(int milliseconds)
    {
        //Arrange
        using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct), loggerFactory: NullLoggerFactory.Instance);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var error = Record.Exception(() => producer.Requeue(message, _queueName, TimeSpan.FromMilliseconds(milliseconds)));

        //Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public async Task When_a_retry_is_returned_should_keep_it_for_queue_targeted_outbox_replay()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Fanout);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        var replayTopic = new RoutingKey("accounting-retry");
        var outbox = new InMemoryOutbox(TimeProvider.System);
        connection.UseRequeueOutbox(outbox, replayTopic);
        var context = new RequestContext();
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();
        original.Header.UpdateHandledCount();
        original.Header.Bag["cloudEvents_id"] = "event-for-replay";
        using var admin = _broker.CreateModel();
        admin.ExchangeDeclare($"{_exchangeName}.0", ExchangeType.Topic, durable: true);
        using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        using var registry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            [replayTopic] = new RmqMessageProducer(connection, new RmqPublication { Topic = replayTopic }, loggerFactory: NullLoggerFactory.Instance)
        });
        using var mappers = new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => throw new InvalidOperationException()), null);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            registry, new ResiliencePipelineRegistry<string>().AddBrighterDefault(), mappers,
            new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(), null,
            new FindPublicationByPublicationTopicOrRequestType(), NullLoggerFactory.Instance, outbox);

        //Act
        for (var delivery = 0; delivery < 3; delivery++)
            Assert.Throws<ChannelFailureException>(() => producer.Requeue(original, _queueName, TimeSpan.FromTicks(1)));

        var pending = Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, context));
        Assert.Equal(_topic, pending.Header.Topic);
        Assert.Equal(replayTopic.Value, pending.Header.Bag[Message.ProducerTopicHeaderName]);
        Assert.NotEqual(original.Id, pending.Id);
        Assert.False(original.Header.Bag.ContainsKey(Message.ProducerTopicHeaderName));

        using var target = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        using var other = new RmqMessageConsumer(connection, _otherQueueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        target.Purge();
        other.Purge();
        var clock = Stopwatch.StartNew();
        await mediator.ClearOutboxAsync([pending.Id], context);

        //Assert
        var delivered = Assert.Single(target.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(delivered.IsEmpty);
        Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(1));
        Assert.Equal(original.Id.Value, delivered.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.Equal("event-for-replay", delivered.Header.Bag["cloudEvents:id"]);
        Assert.Equal("event-for-replay", delivered.Header.Bag["cloudEvents_id"]);
        new RmqMessageAssertion().Assert(original, delivered);
        delivered.Header.UpdateHandledCount();
        Assert.True(target.Requeue(delivered, TimeSpan.Zero));
        var nextAttempt = Assert.Single(target.Receive(TimeSpan.FromSeconds(5)));
        Assert.False(nextAttempt.IsEmpty);
        Assert.NotEqual(pending.Id, nextAttempt.Id);
        Assert.Equal(delivered.Header.HandledCount, nextAttempt.Header.HandledCount);
        target.Acknowledge(nextAttempt);
        Assert.True(Assert.Single(other.Receive(TimeSpan.FromMilliseconds(300))).IsEmpty);
        Assert.Empty(outbox.OutstandingMessages(TimeSpan.Zero, context));
    }

    [Fact]
    public void When_a_short_retry_follows_a_long_retry_should_deliver_the_short_retry_first()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        using var target = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        target.Purge();
        var first = new DefaultMessageBuilder().SetTopic(_topic).Build();
        var second = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        producer.Requeue(first, _queueName, TimeSpan.FromSeconds(4));
        var elapsed = Stopwatch.StartNew();
        producer.Requeue(second, _queueName, TimeSpan.FromTicks(1));

        //Assert
        var shortRetry = Assert.Single(target.Receive(TimeSpan.FromSeconds(8)));
        Assert.Equal(second.Id.Value, shortRetry.Header.Bag[Message.OriginalMessageIdHeaderName]);
        Assert.True(elapsed.Elapsed >= TimeSpan.FromSeconds(1));
        target.Acknowledge(shortRetry);
        var longRetry = Assert.Single(target.Receive(TimeSpan.FromSeconds(8)));
        Assert.Equal(first.Id.Value, longRetry.Header.Bag[Message.OriginalMessageIdHeaderName]);
        target.Acknowledge(longRetry);
    }

    [Fact]
    public void When_the_delay_is_at_the_limit_should_route_to_the_highest_waiting_queue()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        consumer.Purge();
        using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        producer.Requeue(original, _queueName, TimeSpan.FromSeconds(65535));

        //Assert
        using var admin = _broker.CreateModel();
        Assert.Equal(1u, admin.MessageCount($"{_exchangeName}.15"));
    }

    [Fact]
    public void When_global_scheduler_lacks_the_requeue_capability_should_reject_configuration()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        var factory = new RmqMessageConsumerFactory(connection, NullLoggerFactory.Instance, new SpyMessageSchedulerSync())
        {
            Publication = new RmqPublication { RequeueScheduler = RequeueSchedulerMode.Global }
        };
        var subscription = new RmqSubscription(new SubscriptionName("missing-scheduler"), _queueName, _topic,
            requestType: typeof(Command), messagePumpType: MessagePumpType.Reactor, makeChannels: OnMissingChannel.Assume);

        //Act
        var error = Record.Exception(() => factory.Create(subscription));

        //Assert
        Assert.Contains(nameof(IAmAMessageRequeueSchedulerSync), Assert.IsType<ConfigurationException>(error).Message);
    }

    [Fact]
    public void When_an_ack_arrives_after_the_retry_timeout_should_leave_the_outbox_entry_pending()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.ContinuationTimeout = 1;
        var outbox = new InMemoryOutbox(TimeProvider.System);
        connection.UseRequeueOutbox(outbox, _topic);
        using var target = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        target.Purge();
        using var producer = new CoalescingConfirmsRmqProducer(connection);
        var confirmations = new List<PublishConfirmationResult>();
        producer.OnMessagePublished += confirmations.Add;
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        Assert.Throws<ChannelFailureException>(() => producer.Requeue(original, _queueName, TimeSpan.Zero));
        producer.Confirms.RaiseAck(deliveryTag: 1, multiple: false);

        //Assert
        Assert.Empty(confirmations);
        Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext()));
    }

    [Fact]
    public async Task When_cancelling_outbox_replay_before_confirmation_should_ignore_a_late_ack()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.ContinuationTimeout = 1;
        var outbox = new InMemoryOutbox(TimeProvider.System);
        connection.UseRequeueOutbox(outbox, _topic);
        using var target = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, loggerFactory: NullLoggerFactory.Instance);
        target.Purge();
        using var producer = new CoalescingConfirmsRmqProducer(connection);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();
        Assert.Throws<ChannelFailureException>(() => producer.Requeue(original, _queueName, TimeSpan.Zero));
        target.Acknowledge(Assert.Single(target.Receive(TimeSpan.FromSeconds(5))));
        var pending = Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext()));
        var confirmations = new List<PublishConfirmationResult>();
        producer.OnMessagePublished += confirmations.Add;
        connection.ContinuationTimeout = 15;
        using var cancellation = new CancellationTokenSource();

        //Act
        var replay = producer.SendAsync(pending, cancellation.Token);
        var delivery = Assert.Single(target.Receive(TimeSpan.FromSeconds(5)));
        Assert.Equal(pending.Id, delivery.Id);
        cancellation.Cancel();
        producer.Confirms.RaiseAck(deliveryTag: 2, multiple: false);

        //Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => replay);
        Assert.Empty(confirmations);
        target.Acknowledge(delivery);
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

    public void Dispose()
    {
        if (_broker == null)
            return;

        using (_broker)
        {
            using var channel = _broker.CreateModel();
            channel.QueueDelete(_queueName.Value);
            channel.QueueDelete(_otherQueueName.Value);
            channel.ExchangeDelete(_exchangeName);
            if (_privateTopology)
            {
                channel.ExchangeDelete($"{_exchangeName}.delivery");
                for (var level = 0; level < 16; level++)
                {
                    var stage = $"{_exchangeName}.{level}";
                    channel.QueueDelete(stage);
                    channel.ExchangeDelete(stage);
                }
            }
        }
    }
}
