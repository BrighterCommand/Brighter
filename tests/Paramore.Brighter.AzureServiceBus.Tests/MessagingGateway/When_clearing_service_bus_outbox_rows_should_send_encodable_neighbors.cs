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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Paramore.Brighter.AzureServiceBus.Tests.Fakes;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class ServiceBusOutboxEncodingTests
{
    [Theory]
    [InlineData(false, 2, "not JSON")]
    [InlineData(true, 2, "not JSON")]
    [InlineData(false, 1, "not JSON")]
    [InlineData(true, 1, "not JSON")]
    [InlineData(false, 2, """{"a":1,"a":2}""")]
    [InlineData(true, 2, """{"a":1,"a":2}""")]
    public async Task When_clearing_service_bus_outbox_rows_should_send_encodable_neighbors(bool bulk, int pageSize, string body)
    {
        //Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var topic = new RoutingKey("orders");
        var publication = new AzureServiceBusPublication
        {
            Topic = topic, MakeChannels = OnMissingChannel.Assume,
            WireMapping = new WireMessageMapping().Map(WireField.MessageId, WireTarget.Body("id"))
        };
        var sender = new FakeServiceBusSenderWrapper { TryAddMessageCallBack = _ => false };
        using var registry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            [new ProducerKey(topic, publication.Type)] = new AzureServiceBusQueueMessageProducer(new FakeAdministrationClient(),
                new FakeServiceBusSenderProvider(sender), publication)
        });
        var outbox = new InMemoryOutbox(TimeProvider.System);
        var breaker = new InMemoryOutboxCircuitBreaker();
        var context = new RequestContext();
        var mappers = new MessageMapperRegistry(null, new SimpleMessageMapperFactoryAsync(_ => throw new InvalidOperationException()));
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(registry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(), mappers,
            new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(), null,
            new FindPublicationByPublicationTopicOrRequestType(), outbox, breaker);
        var invalid = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT)
        {
            TimeStamp = DateTimeOffset.UtcNow.AddMinutes(-1)
        }, new MessageBody(body));
        var valid = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("{}"));
        outbox.Add(invalid, context);
        outbox.Add(valid, context);

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(pageSize, TimeSpan.Zero, bulk, context, cancellationToken: timeout.Token);

        //Assert
        var outstanding = Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, context));
        Assert.Equal(invalid.Id, outstanding.Id);
        Assert.Equal(body, outstanding.Body.Value);
        Assert.DoesNotContain(topic, breaker.TrippedTopics);
        using var payload = JsonDocument.Parse(Assert.Single(sender.SentMessages).Body.ToMemory());
        Assert.Equal(valid.Id.Value, payload.RootElement.GetProperty("id").GetString());
    }
}
