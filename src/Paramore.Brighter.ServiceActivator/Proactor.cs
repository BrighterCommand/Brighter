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
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Actions;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Tasks;
using Polly.CircuitBreaker;

namespace Paramore.Brighter.ServiceActivator
{
    /// <summary>
    /// Used when we don't want to block for I/O, but queue on a completion port and be notified when done
    /// <remarks>See <a href ="https://www.dre.vanderbilt.edu/~schmidt/PDF/Proactor.pdf">Proactor Pattern</a></remarks> 
    /// </summary>
    public partial class Proactor : MessagePump, IAmAMessagePump
    {
        private readonly Func<Message, Type> _mapRequestType;
        private readonly TransformPipelineBuilderAsync _transformPipelineBuilder;


        /// <summary>
        /// Constructs a message pump 
        /// </summary>
        /// <param name="commandProcessor">Provides a way to grab a command processor correctly scoped</param>
        /// <param name="mapRequestType">Pass in a <see cref="Func{T,TResult}" />which we use to determine the type of message on the channel. For a datatype channel, always returns the same type, for cloud events uses the header type</param>
        /// <param name="messageMapperRegistry">The registry of mappers</param>
        /// <param name="messageTransformerFactory">The factory that lets us create instances of transforms</param>
        /// <param name="requestContextFactory">A factory to create instances of request synchronizationHelper, used to add synchronizationHelper to a pipeline</param>
        /// <param name="channel">The channel to read messages from</param>
        /// <param name="tracer">What is the tracer we will use for telemetry</param>
        /// <param name="instrumentationOptions">When creating a span for <see cref="CommandProcessor"/> operations how noisy should the attributes be</param>
        /// <param name="timeProvider">The <see cref="TimeProvider"/> used by the pump. Defaults to TimeProvider.System, intended for testing</param>
        public Proactor(
            IAmACommandProcessor commandProcessor,
            Func<Message, Type> mapRequestType,
            IAmAMessageMapperRegistryAsync messageMapperRegistry, 
            IAmAMessageTransformerFactoryAsync messageTransformerFactory,
            IAmARequestContextFactory requestContextFactory,
            IAmAChannelAsync channel,
            IAmABrighterTracer? tracer = null,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.All,
            TimeProvider? timeProvider = null) 
            : base(commandProcessor, requestContextFactory, tracer, instrumentationOptions, timeProvider)
        {
            _mapRequestType = mapRequestType;
            _transformPipelineBuilder = new TransformPipelineBuilderAsync(messageMapperRegistry, messageTransformerFactory, instrumentationOptions);
            Channel = channel;
        }

        /// <summary>
        /// The channel to receive messages from
        /// </summary>
        public IAmAChannelAsync Channel { get; set; }
        
        /// <summary>
        /// The <see cref="MessagePumpType"/> of this message pump; indicates Reactor or Proactor
        /// </summary>
        public override MessagePumpType MessagePumpType => MessagePumpType.Proactor;
        
        /// <summary>
        /// Runs the message pump, performing the following:
        /// - Gets a message from a queue/stream
        /// - Translates the message to the local type system
        /// - Dispatches the message to waiting handlers
        /// - Handles any exceptions that occur during the dispatch and tries to keep the pump alive  
        /// </summary>
        /// <exception cref="Exception"></exception>
        public void Run()
        {
            //NOTE: Don't make this a method body, as opposed to an expression, unless you want it to
            //break deep in AsyncTaskMethodBuilder for some hard to explain reasons
            BrighterAsyncContext.Run(() => EventLoop());
        }

        private async Task<bool> TryAcknowledgeMessageAsync(Message message)
        {
            Log.AcknowledgeMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);

            try
            {
                await Channel.AcknowledgeAsync(message);
                return true;
            }
            catch (Exception exception)
            {
                Log.FailedToAcknowledgeMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                await ReleaseUnsettledMessageAsync(message);
                return false;
            }
        }
        
        private async Task DispatchRequest<TRequest>(TRequest request, RequestContext requestContext) where TRequest : class, IRequest
        {
            Log.DispatchingMessage(s_logger, request.Id.Value, Thread.CurrentThread.ManagedThreadId, Channel.Name);
            requestContext.Span?.AddEvent(new ActivityEvent("Dispatch Message"));

            switch (request)
            {
                case ICommand:
                {
                    await CommandProcessor
                        .SendAsync(request,requestContext, continueOnCapturedContext: true, default);
                    break;
                }
                case IEvent:
                {
                    await CommandProcessor
                        .PublishAsync(request, requestContext, continueOnCapturedContext: true, default);
                    break;
                }
                default:
                    throw new InvalidMessageAction($"Mapped request type '{request.GetType().FullName}' must implement ICommand or IEvent.");
            }
        }

        private async Task EventLoop()
        {
            var messagingSystem = (Channel as IHaveAMessagingSystem)?.MessagingSystem ?? MessagingSystem.InternalBus;
            var pumpSpan = Tracer?.CreateMessagePumpSpan(MessagePumpSpanOperation.Begin, Channel.RoutingKey, messagingSystem, InstrumentationOptions);
            try
            {

                do
                {
                    if (UnacceptableMessageLimitReached())
                    {
                        await Channel.DisposeAsync();
                        Status = MessagePumpStatus.MP_LIMIT_EXCEEDED;
                        break;
                    }

                    Log.ReceivingMessagesFromChannel(s_logger, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);

                    // receive span covers only the broker call so its Duration reflects broker latency, not dispatch
                    Activity? receiveSpan = null;
                    Message? message = null;
                    // serialized once on the receive span and reused by the process span
                    string? headerJson = null;
                    try
                    {
                        try
                        {
                            receiveSpan = Tracer?.CreateReceiveSpan(Channel.RoutingKey, messagingSystem, InstrumentationOptions);
                            message = await Channel.ReceiveAsync(TimeOut);
                            if (TryTakeRequeue(message, out var pendingDelay))
                            {
                                await PublishRequeueAsync(message, pendingDelay);
                                continue;
                            }
                            headerJson = Tracer?.EnrichReceiveSpan(receiveSpan, message, InstrumentationOptions);
                            // only propagate consumer context when we have a receive span: baggage propagation was
                            // historically gated on the span existing (sampled in, instrumentation enabled), so keep it so
                            if (receiveSpan is not null)
                                Tracer?.PropagateConsumerContext(message);
                        }
                        catch (ChannelFailureException ex) when (ex.InnerException is BrokenCircuitException)
                        {
                            RecordChannelFailure();
                            Log.BrokenCircuitExceptionMessages(s_logger, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            receiveSpan?.AddException(ex);
                            receiveSpan?.SetStatus(ActivityStatusCode.Error, ex.Message);
                            await Task.Delay(ChannelFailureDelay);
                            continue;
                        }
                        catch (ChannelFailureException ex)
                        {
                            RecordChannelFailure();
                            Log.ChannelFailureExceptionMessages(s_logger, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            receiveSpan?.AddException(ex);
                            receiveSpan?.SetStatus(ActivityStatusCode.Error, ex.Message);
                            await Task.Delay(ChannelFailureDelay);
                            continue;
                        }
                        catch (Exception ex)
                        {
                            Log.ExceptionReceivingMessages(s_logger, ex, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            receiveSpan?.AddException(ex);
                            receiveSpan?.SetStatus(ActivityStatusCode.Error, ex.Message);
                        }

                        if (message is null)
                        {
                            await Channel.DisposeAsync();
                            receiveSpan?.SetStatus(ActivityStatusCode.Error, NoMessageReceivedDescription);
                            Status = MessagePumpStatus.MP_ERROR;
                            throw new Exception(NoMessageReceivedDescription);
                        }

                        ResetChannelFailures();

                        // empty queue
#pragma warning disable CS0618 // Message types still identify pump control signals.
                        if (message.Header.MessageType == MessageType.MT_NONE)
#pragma warning restore CS0618
                        {
                            await Task.Delay(EmptyChannelDelay);
                            continue;
                        }

                        // failed to parse a message from the incoming data
#pragma warning disable CS0618 // Message types still identify pump control signals.
                        if (message.Header.MessageType == MessageType.MT_UNACCEPTABLE)
#pragma warning restore CS0618
                        {
                            Log.FailedToParseMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            var description = $"MessagePump: Failed to parse a message from the incoming message with id {message.Id} from {Channel.Name} on thread # {Environment.CurrentManagedThreadId}";
                            receiveSpan?.SetStatus(ActivityStatusCode.Error, description);
                            IncrementUnacceptableMessageCount();
                            await RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, description));

                            continue;
                        }

                        // QUIT command
#pragma warning disable CS0618 // Message types still identify pump control signals.
                        if (message.Header.MessageType == MessageType.MT_QUIT)
#pragma warning restore CS0618
                        {
                            Log.QuitReceivingMessages(s_logger, Channel.Name, Environment.CurrentManagedThreadId);
                            await Channel.DisposeAsync();
                            Status = MessagePumpStatus.MP_STOPPED;
                            break;
                        }
                    }
                    finally
                    {
                        Tracer?.EndSpan(receiveSpan);
                    }

                    Activity? processSpan = Tracer?.CreateSpan(MessagePumpSpanOperation.Process, message, messagingSystem, InstrumentationOptions, headerJson);
                    object? unwrapPipeline = null;
                    MessageDelivery? delivery = null;
                    var dispatchSucceeded = false;
                    try
                    {
                        try
                        {
                            RequestContext context = InitRequestContext(processSpan, message);
                            delivery = new MessageDelivery(context);

                            var request = await TranslateMessage(message, context, pipeline => unwrapPipeline = pipeline);

                            if (!delivery.HasPendingCleanup)
                            {
                                await ReleasePipelineAsync(unwrapPipeline, message);
                                unwrapPipeline = null;
                            }

                            delivery.BeginDispatch(request);
                            await InvokeDispatchRequest(request, context);
                            dispatchSucceeded = !delivery.HasInFlightDuplicate;

                            if (dispatchSucceeded)
                                processSpan?.SetStatus(ActivityStatusCode.Ok);
                        }
                        catch (AggregateException aggregateException)
                        {
                            var stop = false;
                            DeferMessageAction? deferAction = null;
                            DontAckAction? dontAck = null;
                            var reject = false;
                            var invalidMessage = false;
                            string? rejectReason = null;

                            foreach (var exception in aggregateException.InnerExceptions)
                            {
                                if (exception is ConfigurationException configurationException)
                                {
                                    Log.StoppingReceivingMessages(s_logger, configurationException, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                                    stop = true;
                                    Status = MessagePumpStatus.MP_ERROR;
                                    break;
                                }

                                if (exception is DeferMessageAction da)
                                {
                                    deferAction = da;
                                    continue;
                                }

                                if (exception is DontAckAction dontAckAction)
                                {
                                    dontAck = dontAckAction;
                                    continue;
                                }

                                if (exception is RejectMessageAction rejectMessageAction)
                                {
                                    reject = true;
                                    rejectReason = rejectMessageAction.Message;
                                    continue;
                                }

                                if (exception is InvalidMessageAction invalidMessageAction)
                                {
                                    invalidMessage = true;
                                    rejectReason = invalidMessageAction.Message;
                                    continue;
                                }

                                Log.FailedToDispatchMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            }

                            if (deferAction != null)
                            {
                                Log.DeferringMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Deferring message {message.Id} for later action");
                                if (await RequeueMessage(message, deferAction.Delay))
                                    continue;
                            }

                            if (dontAck != null)
                            {
                                Log.NotAcknowledgingMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                                if (dontAck.InnerException != null)
                                    Log.DontAckActionInnerException(s_logger, dontAck.InnerException, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Don't Ack Thrown. Not acknowledging message {message.Id}");
                                await NackMessageAsync(message);
                                IncrementUnacceptableMessageCount();
                                await Task.Delay(DontAckDelay);
                                continue;
                            }

                            if (reject)
                            {
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Rejecting message {message.Id}");
                                IncrementUnacceptableMessageCount();
                                await RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, rejectReason));
                                continue;
                            }

                            if (invalidMessage)
                            {
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Invalid message {message.Id}");
                                IncrementUnacceptableMessageCount();
                                await RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, rejectReason));
                                continue;
                            }

                            if (stop)
                            {
                                await RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, $"Not processed due to configuration exception: {rejectReason}"));
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"MessagePump: Stopping receiving of messages from {Channel.Name} with {Channel.RoutingKey} on thread # {Environment.CurrentManagedThreadId}");
                                await Channel.DisposeAsync();
                                break;
                            }

                            processSpan?.SetStatus(ActivityStatusCode.Error, $"MessagePump: Failed to dispatch message {message.Id} from {Channel.Name} with {Channel.RoutingKey}  on thread # {Environment.CurrentManagedThreadId}");
                        }
                        catch (ConfigurationException configurationException)
                        {
                            Log.StoppingReceivingMessages2(s_logger, configurationException, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            await RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError,$"Not processed due to configuration exception: {configurationException.Message}"));
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"MessagePump: Stopping receiving of messages from {Channel.Name} on thread # {Environment.CurrentManagedThreadId}");
                            await Channel.DisposeAsync();
                            Status = MessagePumpStatus.MP_ERROR;
                            break;
                        }
                        catch (DeferMessageAction deferAction)
                        {
                            Log.DeferringMessage2(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);

                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Deferring message {message.Id} for later action");

                            if (await RequeueMessage(message, deferAction.Delay)) continue;
                        }
                        catch (DontAckAction dontAckAction)
                        {
                            Log.NotAcknowledgingMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            if (dontAckAction.InnerException != null)
                                Log.DontAckActionInnerException(s_logger, dontAckAction.InnerException, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Don't Ack Thrown. Not acknowledging message {message.Id}");
                            await NackMessageAsync(message);
                            IncrementUnacceptableMessageCount();
                            await Task.Delay(DontAckDelay);
                            continue;
                        }
                        catch (RejectMessageAction rejectMessageAction)
                        {
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Rejecting message {message.Id}");
                            IncrementUnacceptableMessageCount();
                            await RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, rejectMessageAction.Message));

                            continue;
                        }
                        catch (InvalidMessageAction invalidMessageAction)
                        {
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Invalid message {message.Id}");
                            IncrementUnacceptableMessageCount();
                            await RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, invalidMessageAction.Message));
                            continue;
                        }
                        catch (MessageMappingException messageMappingException)
                        {
                            var description = $"MessagePump: Failed to map message {message.Id} from {Channel.Name} with {Channel.RoutingKey} on thread # {Thread.CurrentThread.ManagedThreadId}";
                            Log.FailedToMapMessage(s_logger, messageMappingException, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            IncrementUnacceptableMessageCount();
                            processSpan?.SetStatus(ActivityStatusCode.Error, description);
                            await RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, description));
                            continue;
                        }
                        catch (Exception e)
                        {
                            Log.FailedToDispatchMessage2(s_logger, e, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            IncrementUnacceptableMessageCount();
                            processSpan?.SetStatus(ActivityStatusCode.Error,$"MessagePump: Failed to dispatch message '{message.Id}' from {Channel.Name} with {Channel.RoutingKey} on thread # {Environment.CurrentManagedThreadId}");
                        }
                        finally
                        {
                            Tracer?.EndSpan(processSpan);
                        }

                        if (delivery?.HasInFlightDuplicate == true)
                        {
                            await Task.Delay(InFlightDuplicateDelay);
                            await NackMessageAsync(message);
                            continue;
                        }

                        if (await TryAcknowledgeMessageAsync(message) && dispatchSucceeded)
                            await delivery!.CompleteAsync();
                    }
                    finally
                    {
                        await ReleasePipelineAsync(unwrapPipeline, message);
                        delivery?.Dispose();
                    }

                } while (true);

                Log.FinishedRunningMessageLoop(s_logger, Channel.Name, Channel.RoutingKey.Value, Thread.CurrentThread.ManagedThreadId);
            }
            finally
            {
                Tracer?.EndSpan(pumpSpan);
            }
        }

        private async Task InvokeDispatchRequest(IRequest request, RequestContext context)
        {
            // NOTE: DispatchRequest<TRequest> is a generic method constrained to TRequest : class, IRequest, but at runtime
            // we only have an IRequest reference due to the dynamic type lookup. To call the generic method with the actual
            // runtime type (e.g., MyEvent), we need to use reflection to construct and invoke the generic method with the correct type.

            try
            {
                MethodInfo? dispatchMethod = MakeDispatchMethod(request);

                await (Task)dispatchMethod.Invoke(this, [request, context])!;
            }
            catch (TargetInvocationException tie)
            {
                throw tie.InnerException ?? tie; // Unwrap the inner exception if it exists
            }
        }

        private MethodInfo MakeDispatchMethod(IRequest request)
        {
            var requestType = request.GetType();
            MethodInfo? dispatchMethod;
            if (DispatchMethodCache.TryGetValue(request.GetType(), out var cachedDispatchMethod))
            {
                dispatchMethod = cachedDispatchMethod;
            }
            else
            {
                dispatchMethod = typeof(Proactor)
                    .GetMethod(nameof(DispatchRequest), BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.MakeGenericMethod(requestType);
                DispatchMethodCache[requestType] = dispatchMethod!;
            }

            if (dispatchMethod is null)
            {
                throw new InvalidOperationException($"Could not find DispatchRequest method for type {requestType.FullName}");
            }

            return dispatchMethod;
        }

        private object? MakeUnwrapPipeline(Type requestType)
        {
            MethodInfo typedPipelineFactory;
            if (UnWrapPipelineFactoryCache.TryGetValue(requestType, out var cachedPipelineFactory))
            {
                typedPipelineFactory = cachedPipelineFactory;
            }
            else
            {
                // Get the generic method definition
                var pipelineFactory =
                    typeof(TransformPipelineBuilderAsync).GetMethod(nameof(TransformPipelineBuilderAsync.BuildUnwrapPipeline), Type.EmptyTypes);

                // Make the generic method with the runtime type
                typedPipelineFactory = pipelineFactory!.MakeGenericMethod(requestType);
                UnWrapPipelineFactoryCache[requestType] = typedPipelineFactory;
            }

            // Invoke the method to get the pipeline instance
            var pipeline = typedPipelineFactory.Invoke(_transformPipelineBuilder, null);
            return pipeline;
        }

        private RequestContext InitRequestContext(Activity? span, Message message)
        {
            var context = RequestContextFactory.Create();
            context.Span = span;
            context.OriginatingMessage = message;
            context.Bag.AddOrUpdate("ChannelName", Channel.Name, (_, _) => Channel.Name);
            context.Bag.AddOrUpdate("RequestStart", PumpTimeProvider.GetUtcNow(), (_, _) => PumpTimeProvider.GetUtcNow());
            return context;
        }

        // Returns true after a failed reject too: false would make a requeue caller acknowledge, and so lose, the message.
        private async Task<bool> RejectMessage(Message message, MessageRejectionReason reason )
        {
            Log.RejectingMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
            
            message.Header.Bag[Message.RejectionReasonHeaderName] = $"Message rejected reason: {reason.RejectionReason} Description: {reason.Description}";
            
            try
            {
                return await Channel.RejectAsync(message, reason);
            }
            catch (Exception exception)
            {
                Log.FailedToRejectMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                await ReleaseUnsettledMessageAsync(message);
                return true;
            }
        }

        private async Task<bool> RequeueMessage(Message message, TimeSpan? delay = null)
        {
            message.Header.UpdateHandledCount();

            if (DiscardRequeuedMessagesEnabled())
            {
                if (message.HandledCountReached(RequeueCount))
                {
                    var originalMessageId = message.Header.Bag.TryGetValue(Message.OriginalMessageIdHeaderName, out object? value) ? value?.ToString() : null;
                    var messageId = string.IsNullOrEmpty(originalMessageId) ? message.Id.Value : originalMessageId;

                    Log.DroppingMessage(s_logger, RequeueCount, message.Id.Value, string.IsNullOrEmpty(originalMessageId)
                            ? string.Empty
                            : $" (original message id {originalMessageId})", Channel.Name, Channel.RoutingKey.Value, Thread.CurrentThread.ManagedThreadId);

                    IncrementUnacceptableMessageCount();
                    return await RejectMessage(message, new MessageRejectionReason(
                        RejectionReason.DeliveryError,
                        $"Handle Count Exceeded for message {messageId}")
                    );
                }
            }

            Log.ReQueueingMessage(s_logger, message.Id.Value, Thread.CurrentThread.ManagedThreadId, Channel.Name, Channel.RoutingKey.Value);

            return await PublishRequeueAsync(message, delay ?? RequeueDelay);
        }

        private async Task<bool> PublishRequeueAsync(Message message, TimeSpan delay)
        {
            try
            {
                return await Channel.RequeueAsync(message, delay);
            }
            catch (Exception exception)
            {
                Log.FailedToRequeueMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                if (exception is ChannelFailureException { RetryOnSameDelivery: true })
                {
                    ScheduleRequeue(Channel, message, delay);
                    await Task.Delay(DontAckDelay);
                    return true;
                }
                if (exception.Data[ChannelFailureException.StopPumpOnRequeueFailureKey] is true)
                {
                    Log.StoppingReceivingMessages(s_logger, exception, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                    Channel.Stop(Channel.RoutingKey);
                    return true;
                }
                await ReleaseUnsettledMessageAsync(message);
                // Skip acknowledgment: the broker may still hold the original delivery.
                return true;
            }
        }

        private async Task ReleaseUnsettledMessageAsync(Message message)
        {
            await NackMessageAsync(message);
            await Task.Delay(DontAckDelay);
        }

        private async Task NackMessageAsync(Message message)
        {
            try
            {
                await Channel.NackAsync(message);
            }
            catch (Exception exception)
            {
                Log.FailedToNackMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
            }
        }
        
        private async Task<IRequest> TranslateMessage(Message message, RequestContext requestContext, Action<object> onPipelineCreated, CancellationToken cancellationToken = default)
        {
            Log.TranslateMessage(s_logger, message.Id.Value, Thread.CurrentThread.ManagedThreadId);
            requestContext.Span?.AddEvent(new ActivityEvent("Translate Message"));

            var requestType = _mapRequestType(message);
            if (requestType == null)
                throw new MessageMappingException($"Failed to find request type for message {message.Id} ", 
                    new ArgumentNullException(nameof(requestType), "The request type cannot be null."));

            object? pipeline = null;
            try
            {
                pipeline = MakeUnwrapPipeline(requestType);
                onPipelineCreated(pipeline!);

                // Call UnwrapAsync on the pipeline
                var unwrapMethod = pipeline!.GetType().GetMethod("UnwrapAsync");
                var task = (Task)unwrapMethod!.Invoke(pipeline, [message, requestContext, cancellationToken])!;
                await task.ConfigureAwait(false);
                var resultProperty = task.GetType().GetProperty("Result");
                return (IRequest)resultProperty!.GetValue(task)!;
            }
            catch (ConfigurationException)
            {
                throw;
            }
            catch (TargetInvocationException tie)
            {
                // Unwrap exceptions thrown from reflected method invocation
                var innerException = tie.InnerException;
                if (innerException is InvalidMessageAction or RejectMessageAction or DeferMessageAction or DontAckAction)
                    throw innerException;
                throw new MessageMappingException($"Failed to map message {message.Id} of {requestType.FullName} using transform pipeline ", innerException ?? tie);
            }
            catch (Exception exception) when (exception is InvalidMessageAction or RejectMessageAction or DeferMessageAction)
            {
                // Re-throw action exceptions directly so they are handled by the message pump
                throw;
            }
            catch (Exception exception)
            {
                throw new MessageMappingException($"Failed to map message {message.Id} of {requestType.FullName} using transform pipeline ", exception);
            }
        }

        private async ValueTask ReleasePipelineAsync(object? pipeline, Message message)
        {
            if (pipeline is not IAsyncDisposable lifetime) return;
            try
            {
                await lifetime.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                Log.FailedToReleasePipeline(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
            }
        }

        private bool UnacceptableMessageLimitReached()
        {
            if (UnacceptableMessageLimit <= 0) return false;
            if (UnacceptableMessageCount < UnacceptableMessageLimit) return false;
            
            Log.UnacceptableMessageLimitReached(s_logger, UnacceptableMessageLimit, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                
            return true;
        }

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Debug, "MessagePump: Acknowledge message {Id} read from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void AcknowledgeMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Dispatching message {Id} from {ChannelName} on thread # {ManagementThreadId}")]
            public static partial void DispatchingMessage(ILogger logger, string id, int managementThreadId, string? channelName);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Receiving messages from channel {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void ReceivingMessagesFromChannel(ILogger logger, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: BrokenCircuitException messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void BrokenCircuitExceptionMessages(ILogger logger, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: ChannelFailureException messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void ChannelFailureExceptionMessages(ILogger logger, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Error, "MessagePump: Exception receiving messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void ExceptionReceivingMessages(ILogger logger, Exception ex, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: Failed to parse a message from the incoming message with id {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void FailedToParseMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Information, "MessagePump: Quit receiving messages from {ChannelName} on thread #{ManagementThreadId}")]
            public static partial void QuitReceivingMessages(ILogger logger, string? channelName, int managementThreadId);
            
            [LoggerMessage(LogLevel.Critical, "MessagePump: Stopping receiving of messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void StoppingReceivingMessages(ILogger logger, Exception ex, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to dispatch message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void FailedToDispatchMessage(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Deferring message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void DeferringMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Critical, "MessagePump: Stopping receiving of messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void StoppingReceivingMessages2(ILogger logger, ConfigurationException ex, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Deferring message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void DeferringMessage2(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: Failed to map message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void FailedToMapMessage(ILogger logger, MessageMappingException ex, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Warning, "MessagePump: Failed to release the transform pipeline for message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; the message was mapped successfully and is unaffected")]
            public static partial void FailedToReleasePipeline(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to dispatch message '{Id}' from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void FailedToDispatchMessage2(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Information, "MessagePump0: Finished running message loop, no longer receiving messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void FinishedRunningMessageLoop(ILogger logger, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Translate message {Id} on thread # {ManagementThreadId}")]
            public static partial void TranslateMessage(ILogger logger, string id, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: Rejecting message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void RejectingMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: Have tried {RequeueCount} times to handle this message {Id}{OriginalMessageId} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}, dropping message.")]
            public static partial void DroppingMessage(ILogger logger, int requeueCount, string id, string originalMessageId, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Re-queueing message {Id} from {ManagementThreadId} on thread # {ChannelName} with {RoutingKey}")]
            public static partial void ReQueueingMessage(ILogger logger, string id, int managementThreadId, ChannelName channelName, string routingKey);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to requeue message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void FailedToRequeueMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to acknowledge message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; releasing it for redelivery")]
            public static partial void FailedToAcknowledgeMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to reject message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; releasing it for redelivery")]
            public static partial void FailedToRejectMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to negatively acknowledge message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; leaving it unacknowledged")]
            public static partial void FailedToNackMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: Not acknowledging message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void NotAcknowledgingMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: DontAckAction inner exception for message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void DontAckActionInnerException(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Critical, "MessagePump: Unacceptable message limit of {UnacceptableMessageLimit} reached, stopping reading messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            public static partial void UnacceptableMessageLimitReached(ILogger logger, int unacceptableMessageLimit, string? channelName, string routingKey, int managementThreadId);
        }
    }
}

