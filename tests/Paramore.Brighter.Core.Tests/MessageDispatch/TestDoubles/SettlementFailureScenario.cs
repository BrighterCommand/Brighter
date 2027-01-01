#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili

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
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.ServiceActivator;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;

internal sealed class SettlementFailureScenario
{
    private readonly IAmAMessagePump _pump;

    public SettlementFailureScenario(bool useProactor, bool isEvent, bool unparseable = false, int requeueCount = -1)
    {
        Consumer = new InMemoryFailingSettlementConsumer(Topic);
        _pump = isEvent
            ? Build<SettlementFailureEvent>(useProactor, unparseable, requeueCount)
            : Build<SettlementFailureCommand>(useProactor, unparseable, requeueCount);
    }

    public RoutingKey Topic { get; } = new("settlement-failure");
    public InMemoryFailingSettlementConsumer Consumer { get; }
    public Id FailingId { get; } = Id.Random();
    public Id SubsequentId { get; } = Id.Random();
    public Exception? HandlerFailure { get; set; }
    public bool MappingFails { get; set; }
    public List<Id> Handled { get; } = [];
    public MessagePumpStatus Status => _pump.Status;

    public void Run() => _pump.Run();

    private void OnHandle(IRequest request)
    {
        Handled.Add(request.Id);
        if (HandlerFailure is not null && request.Id == FailingId)
            throw HandlerFailure;
    }

    private IAmAMessagePump Build<TRequest>(bool useProactor, bool unparseable, int requeueCount)
        where TRequest : class, IRequest, new()
    {
        var publication = new Publication { Topic = Topic };
        var mapper = new SettlementFailureMessageMapper<TRequest>(message => MappingFails && message.Id == FailingId);
        var failing = unparseable
            ? new Message(new MessageHeader(FailingId, Topic, MessageType.MT_UNACCEPTABLE), new MessageBody("payload"))
            : mapper.MapToMessage(new TRequest { Id = FailingId }, publication);
        Consumer.Enqueue(failing, mapper.MapToMessage(new TRequest { Id = SubsequentId }, publication));

        var subscribers = new SubscriberRegistry();
        var mappers = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => mapper),
            new SimpleMessageMapperFactoryAsync(_ => mapper));
        IAmAHandlerFactory handlers;

        if (useProactor)
        {
            subscribers.RegisterAsync<TRequest, SettlementFailureHandlerAsync<TRequest>>();
            handlers = new SimpleHandlerFactoryAsync(_ => new SettlementFailureHandlerAsync<TRequest>(OnHandle));
            mappers.RegisterAsync<TRequest, SettlementFailureMessageMapper<TRequest>>();
        }
        else
        {
            subscribers.Register<TRequest, SettlementFailureHandler<TRequest>>();
            handlers = new SimpleHandlerFactorySync(_ => new SettlementFailureHandler<TRequest>(OnHandle));
            mappers.Register<TRequest, SettlementFailureMessageMapper<TRequest>>();
        }

        PipelineBuilder<TRequest>.ClearPipelineCache();
        var contextFactory = new InMemoryRequestContextFactory();
        var processor = new Brighter.CommandProcessor(
            subscribers, handlers, contextFactory, new PolicyRegistry(),
            new ResiliencePipelineRegistry<string>(), new InMemorySchedulerFactory());
        var channelName = new ChannelName("settlement-failure");

        return useProactor
            ? new ServiceActivator.Proactor(processor, _ => typeof(TRequest), mappers,
                new EmptyMessageTransformerFactoryAsync(), contextFactory,
                new ChannelAsync(channelName, Topic, Consumer)) { RequeueCount = requeueCount, DontAckDelay = TimeSpan.Zero }
            : new ServiceActivator.Reactor(processor, _ => typeof(TRequest), mappers,
                new EmptyMessageTransformerFactory(), contextFactory,
                new Channel(channelName, Topic, Consumer)) { RequeueCount = requeueCount, DontAckDelay = TimeSpan.Zero };
    }
}
