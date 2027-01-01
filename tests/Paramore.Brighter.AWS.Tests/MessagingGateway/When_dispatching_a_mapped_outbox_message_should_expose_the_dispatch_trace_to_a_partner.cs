#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Amazon.SQS.Model;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.AWS.Tests.Helpers;
using Paramore.Brighter.AWS.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.MessagingGateway.AWSSQS;
using Paramore.Brighter.Observability;
using Polly;
using Polly.Registry;

namespace Paramore.Brighter.AWS.Tests.MessagingGateway;

[Property("Category", "AWS")]
public class SqsOutboxWireTraceTests
{
    [Test]
    public async Task When_dispatching_a_mapped_outbox_message_should_expose_the_dispatch_trace_to_a_partner()
    {
        //Arrange
        const string ALIAS = "partner-trace";
        const string BODY = """{"order":42}""";
        using var source = new ActivitySource(nameof(SqsOutboxWireTraceTests));
        using var tracing = Sdk.CreateTracerProviderBuilder().AddSource(source.Name, "Paramore.Brighter").Build();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var name = reaper.TrackQueue($"Outbox-Trace-{Guid.NewGuid():N}");
        var topic = new RoutingKey(name);
        var mapping = new WireMessageMapping().Map(WireField.ReplyTo, WireTarget.Bag("reply-address"))
                    .Map(WireField.TraceParent, WireTarget.Attribute(ALIAS))
            .Map(WireField.MessageId, WireTarget.Body("orderId"));
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        try
        {
            var queue = await sqs.CreateQueueAsync(name, timeout.Token);
            var url = new ChannelName(queue.QueueUrl);
            var subscription = new SqsSubscription<Command>(channelName: url, channelType: ChannelType.PointToPoint,
                findQueueBy: QueueFindBy.Url, messagePumpType: MessagePumpType.Proactor)
            { WireMapping = mapping };
            await using var reader = new SqsMessageConsumerFactory(connection).CreateAsync(subscription);
            using var legacyProducer = new SqsMessageProducer(connection, new SqsPublication(url, findQueueBy: QueueFindBy.Url));
            using var parent = source.StartActivity("order");
            legacyProducer.Span = parent;
            var legacy = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody(BODY));
            await legacyProducer.SendAsync(legacy, timeout.Token);
            var old = await Assert.That(await reader.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();
            await Assert.That(old.Id).IsEqualTo(legacy.Id);
            await Assert.That(old.Header.TraceParent?.Value).IsEqualTo(parent!.Id);
            await reader.AcknowledgeAsync(old, timeout.Token);

            var publication = new SqsPublication(url, findQueueBy: QueueFindBy.Url) { Topic = topic, RequestType = typeof(MyDeferredCommand), WireMapping = mapping };
            using var writer = new SqsMessageProducer(connection, publication);
            using var registry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
            { [new ProducerKey(topic, publication.Type)] = writer });
            var context = new RequestContext { Span = parent };
            var outbox = new InMemoryOutbox(TimeProvider.System);
            var mappers = new MessageMapperRegistry(null, new SimpleMessageMapperFactoryAsync(_ => new MyDeferredCommandMessageMapperAsync()));
            mappers.RegisterAsync<MyDeferredCommand, MyDeferredCommandMessageMapperAsync>();
            var pipelines = new ResiliencePipelineRegistry<string>().AddBrighterDefault();
            var tracer = new BrighterTracer();
            using var bus = new OutboxProducerMediator<Message, CommittableTransaction>(registry,
                pipelines, mappers,
                new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(), tracer,
                new FindPublicationByPublicationTopicOrRequestType(), outbox);
            var processor = new CommandProcessor(new InMemoryRequestContextFactory(), new PolicyRegistry(), pipelines, bus,
                new InMemorySchedulerFactory(), tracer: tracer);
            var order = new MyDeferredCommand { Value = "invoice" };
            Activity? dispatch = null;
            publication.MapToWire = (_, request) => { dispatch = writer.Span; return request; };

            //Act
            var id = await processor.DepositPostAsync(order, context, cancellationToken: timeout.Token);
            var storedBody = (await outbox.GetAsync(id, context)).Body.Value;
            await processor.ClearOutboxAsync([id], context, cancellationToken: timeout.Token);
            var packet = await Assert.That((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = queue.QueueUrl, MessageAttributeNames = ["All"], WaitTimeSeconds = 5
            }, timeout.Token)).Messages).HasSingleItem();

            //Assert
            await Assert.That(dispatch).IsNotNull();
            await Assert.That(dispatch.Kind).IsEqualTo(ActivityKind.Producer);
            await Assert.That(dispatch.Id).IsNotEqualTo(parent.Id);
            await Assert.That(packet.MessageAttributes[ALIAS].StringValue).IsEqualTo(dispatch.Id);
            using var payload = JsonDocument.Parse(packet.Body);
            await Assert.That(payload.RootElement.GetProperty("orderId").GetString()).IsEqualTo(id.Value);
            await Assert.That(storedBody).DoesNotContain("orderId");
            await Assert.That((await outbox.GetAsync(id, context)).Body.Value).IsEqualTo(storedBody);
            await sqs.ChangeMessageVisibilityAsync(queue.QueueUrl, packet.ReceiptHandle, 0, timeout.Token);
            var mapped = await Assert.That(await reader.ReceiveAsync(TimeSpan.FromSeconds(10), timeout.Token)).HasSingleItem();
            await Assert.That(mapped.Id).IsEqualTo(id);
            await Assert.That(mapped.Header.TraceParent?.Value).IsEqualTo(dispatch.Id);
            await reader.AcknowledgeAsync(mapped, timeout.Token);
        }
        finally
        {
            await reaper.ReapAsync();
        }
    }
}
