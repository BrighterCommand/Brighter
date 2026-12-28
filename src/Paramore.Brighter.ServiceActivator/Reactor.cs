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
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Actions;
using Paramore.Brighter.Observability;
using Polly.CircuitBreaker;

namespace Paramore.Brighter.ServiceActivator
{
    /// <summary>
    /// Used when the message pump should block for I/O
    /// Will guarantee strict ordering of the messages on the queue
    /// Predictable performance as only one thread, allows you to configure the number of performers for the number of threads to use
    /// Lower throughput than async
    /// See <a href="https://www.dre.vanderbilt.edu/~schmidt/PDF/reactor-siemens.pdf">Reactor Pattern</a> for more on this approach
    /// </summary>
    public partial class Reactor : MessagePump, IAmAMessagePump
    {
        private readonly Func<Message, Type?> _mapRequestType;
        private readonly TransformPipelineBuilder _transformPipelineBuilder;

        /// <summary>
        /// Constructs a message pump 
        /// </summary>
        /// <param name="commandProcessor">Provides a way to grab a command processor correctly scoped</param>
        /// <param name="mapRequestType">Pass in a <see cref="Func{T,TResult}" />which we use to determine the type of message on the channel. For a datatype channel, always returns the same type, for cloud events uses the header type</param>
        /// <param name="messageMapperRegistry">The registry of mappers</param>
        /// <param name="messageTransformerFactory">The factory that lets us create instances of transforms</param>
        /// <param name="requestContextFactory">A factory to create instances of request synchronizationHelper, used to add synchronizationHelper to a pipeline</param>
        /// <param name="channel">The channel from which to read messages</param>
        /// <param name="tracer">What is the tracer we will use for telemetry</param>
        /// <param name="instrumentationOptions">When creating a span for <see cref="CommandProcessor"/> operations how noisy should the attributes be</param>
        /// <param name="timeProvider">The <see cref="TimeProvider"/> used by the pump. Defaults to TimeProvider.System, intended for testing</param>
        public Reactor(
            IAmACommandProcessor commandProcessor,
            Func<Message, Type> mapRequestType,
            IAmAMessageMapperRegistry messageMapperRegistry, 
            IAmAMessageTransformerFactory messageTransformerFactory,
            IAmARequestContextFactory requestContextFactory,
            IAmAChannelSync channel,
            IAmABrighterTracer? tracer = null,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.All,
            TimeProvider? timeProvider = null) 
            : base(commandProcessor, requestContextFactory, tracer,  instrumentationOptions, timeProvider)
        {
            _mapRequestType = mapRequestType;
            _transformPipelineBuilder = new TransformPipelineBuilder(messageMapperRegistry, messageTransformerFactory, instrumentationOptions);
            Channel = channel;
        }

        /// <summary>
        /// The channel to receive messages from
        /// </summary>
        public IAmAChannelSync Channel { get; set; }
        
        /// <summary>
        /// The <see cref="MessagePumpType"/> of this message pump; indicates Reactor or Proactor
        /// </summary>
        public override MessagePumpType MessagePumpType => MessagePumpType.Reactor;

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
            var messagingSystem = (Channel as IHaveAMessagingSystem)?.MessagingSystem ?? MessagingSystem.InternalBus;
            var pumpSpan = Tracer?.CreateMessagePumpSpan(MessagePumpSpanOperation.Begin, Channel.RoutingKey, messagingSystem, InstrumentationOptions);
            try
            {
                Status = MessagePumpStatus.MP_STARTED;
                do
                {
                    if (UnacceptableMessageLimitReached())
                    {
                        Channel.Dispose();
                        Status = MessagePumpStatus.MP_LIMIT_EXCEEDED;
                        break;
                    }

                    Log.ReceivingMessages(s_logger, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);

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
                            message = Channel.Receive(TimeOut);
                            if (TryTakeRequeue(message, out var pendingDelay))
                            {
                                PublishRequeue(message, pendingDelay);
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
                            Log.BrokenCircuitException(s_logger, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            receiveSpan?.AddException(ex);
                            receiveSpan?.SetStatus(ActivityStatusCode.Error, ex.Message);
                            Thread.Sleep(ChannelFailureDelay); //-- pause pump; blocks consuming thread on empty queue;
                            continue;
                        }
                        catch (ChannelFailureException ex)
                        {
                            RecordChannelFailure();
                            Log.ChannelFailureException(s_logger, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            receiveSpan?.AddException(ex);
                            receiveSpan?.SetStatus(ActivityStatusCode.Error, ex.Message);
                            Thread.Sleep(ChannelFailureDelay); //-- pause pump; blocks consuming thread on empty queue;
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
                            Channel.Dispose();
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
                            Thread.Sleep(EmptyChannelDelay); //-- pause pump; blocks consuming thread on empty queue;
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
                            RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, description));

                            continue;
                        }

                        // QUIT command
#pragma warning disable CS0618 // Message types still identify pump control signals.
                        if (message.Header.MessageType == MessageType.MT_QUIT)
#pragma warning restore CS0618
                        {
                            Log.QuitReceivingMessages(s_logger, Channel.Name, Environment.CurrentManagedThreadId);
                            Channel.Dispose();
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

                            var request = TranslateMessage(message, context, pipeline => unwrapPipeline = pipeline);

                            if (!delivery.HasPendingCleanup)
                            {
                                ReleasePipeline(unwrapPipeline, message);
                                unwrapPipeline = null;
                            }

                            delivery.BeginDispatch(request);
                            InvokeDispatchRequest(request, context);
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
                                    Log.StoppingReceivingMessages(s_logger, configurationException, Channel.Name,
                                        Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                                    stop = true;
                                    rejectReason = configurationException.Message;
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

                                Log.FailedToDispatchMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value,
                                    Environment.CurrentManagedThreadId);
                            }

                            if (deferAction != null)
                            {
                                Log.DeferringMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value,Environment.CurrentManagedThreadId);
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Deferring message {message.Id} for later action");
                                if (RequeueMessage(message, deferAction.Delay))
                                    continue;
                            }

                            if (dontAck != null)
                            {
                                Log.NotAcknowledgingMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                                if (dontAck.InnerException != null)
                                    Log.DontAckActionInnerException(s_logger, dontAck.InnerException, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Don't Ack Thrown. Not acknowledging message {message.Id}");
                                NackMessage(message);
                                IncrementUnacceptableMessageCount();
                                Thread.Sleep(DontAckDelay);
                                continue;
                            }

                            if (reject)
                            {
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Rejecting message {message.Id}");
                                IncrementUnacceptableMessageCount();
                                RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, rejectReason));
                                continue;
                            }

                            if (invalidMessage)
                            {
                                processSpan?.SetStatus(ActivityStatusCode.Error, $"Invalid message {message.Id}");
                                IncrementUnacceptableMessageCount();
                                RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, rejectReason));
                                continue;
                            }

                            if (stop)
                            {
                                RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, $"Not processed due to configuration exception: {rejectReason}"));
                                processSpan?.SetStatus(ActivityStatusCode.Error,
                                    $"MessagePump: Stopping receiving of messages from {Channel.Name} with {Channel.RoutingKey} on thread # {Environment.CurrentManagedThreadId}");
                                Channel.Dispose();
                                Status = MessagePumpStatus.MP_ERROR;
                                break;
                            }

                            processSpan?.SetStatus(ActivityStatusCode.Error,
                                $"MessagePump: Failed to dispatch message {message.Id} from {Channel.Name} with {Channel.RoutingKey}  on thread # {Environment.CurrentManagedThreadId}");
                        }
                        catch (ConfigurationException configurationException)
                        {
                            Log.StoppingReceivingMessages2(s_logger, configurationException, Channel.Name, Channel.RoutingKey.Value,
                                Environment.CurrentManagedThreadId);
                            IncrementUnacceptableMessageCount();
                            RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, $"Not processed due to configuration exception: {configurationException.Message}"));
                            processSpan?.SetStatus(ActivityStatusCode.Error,
                                $"MessagePump: Stopping receiving of messages from {Channel.Name} on thread # {Environment.CurrentManagedThreadId}");
                            Channel.Dispose();
                            Status = MessagePumpStatus.MP_ERROR;
                            break;
                        }
                        catch (DeferMessageAction deferAction)
                        {
                            Log.DeferringMessage2(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Deferring message {message.Id} for later action");
                            if (RequeueMessage(message, deferAction.Delay)) continue;
                        }
                        catch (DontAckAction dontAckAction)
                        {
                            Log.NotAcknowledgingMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            if (dontAckAction.InnerException != null)
                                Log.DontAckActionInnerException(s_logger, dontAckAction.InnerException, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Don't Ack Thrown. Not acknowledging message {message.Id}");
                            NackMessage(message);
                            IncrementUnacceptableMessageCount();
                            Thread.Sleep(DontAckDelay);
                            continue;
                        }
                        catch (RejectMessageAction rejectMessageAction)
                        {
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Rejecting message {message.Id}");
                            IncrementUnacceptableMessageCount();
                            RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, rejectMessageAction.Message));
                            continue;
                        }
                        catch (InvalidMessageAction invalidMessageAction)
                        {
                            processSpan?.SetStatus(ActivityStatusCode.Error, $"Invalid message {message.Id}");
                            IncrementUnacceptableMessageCount();
                            RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, invalidMessageAction.Message));
                            continue;
                        }
                        catch (MessageMappingException messageMappingException)
                        {
                            var description = $"MessagePump: Failed to map message {message.Id} from {Channel.Name} with {Channel.RoutingKey} on thread # {Thread.CurrentThread.ManagedThreadId}";
                            Log.FailedToMapMessage(s_logger, messageMappingException, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                            IncrementUnacceptableMessageCount();
                            processSpan?.SetStatus(ActivityStatusCode.Error, description);
                            RejectMessage(message, new MessageRejectionReason(RejectionReason.Unacceptable, description));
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
                            Thread.Sleep(InFlightDuplicateDelay);
                            NackMessage(message);
                            continue;
                        }

                        if (TryAcknowledgeMessage(message) && dispatchSucceeded)
                            delivery!.Complete();
                    }
                    finally
                    {
                        ReleasePipeline(unwrapPipeline, message);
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

        private bool TryAcknowledgeMessage(Message message)
        {
            Log.AcknowledgeMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);

            try
            {
                Channel.Acknowledge(message);
                return true;
            }
            catch (Exception exception)
            {
                Log.FailedToAcknowledgeMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                ReleaseUnsettledMessage(message);
                return false;
            }
        }
        
        private void DispatchRequest<TRequest>(TRequest request, RequestContext requestContext) where TRequest : class, IRequest
        {
            Log.DispatchingMessage(s_logger, request.Id.Value, Thread.CurrentThread.ManagedThreadId, Channel.Name);
            requestContext.Span?.AddEvent(new ActivityEvent("Dispatch Message"));

            switch (request)
            {
                case ICommand:
                {
                    CommandProcessor.Send(request, requestContext);
                    break;
                }
                case IEvent:
                {
                    CommandProcessor.Publish(request, requestContext);
                    break;
                }
                default:
                    throw new InvalidMessageAction($"Mapped request type '{request.GetType().FullName}' must implement ICommand or IEvent.");
            }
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
        private bool RejectMessage(Message message, MessageRejectionReason reason)
        {
            Log.RejectingMessage(s_logger, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);

            message.Header.Bag[Message.RejectionReasonHeaderName] = $"Message rejected reason: {reason.RejectionReason} Description: {reason.Description}";

            try
            {
                return Channel.Reject(message, reason);
            }
            catch (Exception exception)
            {
                Log.FailedToRejectMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                ReleaseUnsettledMessage(message);
                return true;
            }
        }
        
        private void InvokeDispatchRequest(IRequest request, RequestContext context)
        {
            // NOTE: DispatchRequest<TRequest> is a generic method constrained to TRequest : class, IRequest, but at runtime
            // we only have an IRequest reference due to the dynamic type lookup. To call the generic method with the actual
            // runtime type (e.g., MyEvent), we need to use reflection to construct and invoke the generic method with the correct type.

            try
            {
                MethodInfo dispatchMethod = MakeDispatchMethod(request);

                dispatchMethod.Invoke(this, [request, context]);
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
                dispatchMethod = typeof(Reactor)
                    .GetMethod(nameof(DispatchRequest), BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.MakeGenericMethod(requestType);
                DispatchMethodCache[requestType] = dispatchMethod!;
            }

            if (dispatchMethod is null)
                throw new InvalidOperationException($"Could not find DispatchRequest method for type {requestType.FullName}");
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
                var pipelineFactory = typeof(TransformPipelineBuilder).GetMethod(nameof(TransformPipelineBuilder.BuildUnwrapPipeline), Type.EmptyTypes);

                // Make the generic method with the runtime type
                typedPipelineFactory = pipelineFactory!.MakeGenericMethod(requestType);
                UnWrapPipelineFactoryCache[requestType] = typedPipelineFactory;
            }

            // Invoke the method to get the pipeline instance
            var pipeline = typedPipelineFactory.Invoke(_transformPipelineBuilder, null);
            return pipeline;
        }

        private bool RequeueMessage(Message message, TimeSpan? delay = null)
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
                    return RejectMessage(message, new MessageRejectionReason(RejectionReason.DeliveryError, $"Handle Count Exceeded for message {messageId}"));
                }
            }

            Log.RequeueingMessage(s_logger, message.Id.Value, Thread.CurrentThread.ManagedThreadId, Channel.Name, Channel.RoutingKey.Value);

            return PublishRequeue(message, delay ?? RequeueDelay);
        }

        private bool PublishRequeue(Message message, TimeSpan delay)
        {
            try
            {
                return Channel.Requeue(message, delay);
            }
            catch (Exception exception)
            {
                Log.FailedToRequeueMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                if (exception is ChannelFailureException { RetryOnSameDelivery: true })
                {
                    ScheduleRequeue(Channel, message, delay);
                    Thread.Sleep(DontAckDelay);
                    return true;
                }
                if (exception.Data[ChannelFailureException.StopPumpOnRequeueFailureKey] is true)
                {
                    Log.StoppingReceivingMessages(s_logger, exception, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                    Channel.Stop(Channel.RoutingKey);
                    return true;
                }
                ReleaseUnsettledMessage(message);
                // Skip acknowledgment: the broker may still hold the original delivery.
                return true;
            }
        }

        private void ReleaseUnsettledMessage(Message message)
        {
            NackMessage(message);
            Thread.Sleep(DontAckDelay);
        }

        private void NackMessage(Message message)
        {
            try
            {
                Channel.Nack(message);
            }
            catch (Exception exception)
            {
                Log.FailedToNackMessage(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
            }
        }
        
        private IRequest TranslateMessage(Message message, RequestContext requestContext, Action<object> onPipelineCreated)
        {
            Log.TranslateMessage(s_logger, message.Id.Value, Thread.CurrentThread.ManagedThreadId);
            requestContext.Span?.AddEvent(new ActivityEvent("Translate Message"));

            IRequest request;

            var requestType = _mapRequestType(message);
            if (requestType == null)
                throw new MessageMappingException($"Failed to find request type for message {message.Id} ", 
                    new ArgumentNullException(nameof(requestType), "The request type cannot be null."));
            
            object? pipeline = null;
            try
            {
                pipeline = MakeUnwrapPipeline(requestType);
                onPipelineCreated(pipeline!);

                // Call Unwrap on the pipeline
                var unwrapMethod = pipeline!.GetType().GetMethod("Unwrap");
                request = (IRequest)unwrapMethod!.Invoke(pipeline, [message, requestContext])!;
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

            return request;
        }

        private void ReleasePipeline(object? pipeline, Message message)
        {
            if (pipeline is not IDisposable lifetime) return;
            try
            {
                lifetime.Dispose();
            }
            catch (Exception exception)
            {
                Log.FailedToReleasePipeline(s_logger, exception, message.Id.Value, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
            }
        }

        private bool UnacceptableMessageLimitReached()
        {
            if (UnacceptableMessageLimit <= 0) return false;

            if (UnacceptableMessageCount >= UnacceptableMessageLimit)
            {
                Log.UnacceptableMessageLimitReached(s_logger, UnacceptableMessageLimit, Channel.Name, Channel.RoutingKey.Value, Environment.CurrentManagedThreadId);
                
                return true;
            }
            return false;
        }
        
        private static partial class Log
        {
            [LoggerMessage(LogLevel.Debug, "MessagePump: Receiving messages from channel {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void ReceivingMessages(ILogger logger, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: BrokenCircuitException messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void BrokenCircuitException(ILogger logger, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: ChannelFailureException messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void ChannelFailureException(ILogger logger, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Error, "MessagePump: Exception receiving messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void ExceptionReceivingMessages(ILogger logger, Exception ex, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: Failed to parse a message from the incoming message with id {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void FailedToParseMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Information, "MessagePump: Quit receiving messages from {ChannelName} on thread #{ManagementThreadId}")]
            internal static partial void QuitReceivingMessages(ILogger logger, string? channelName, int managementThreadId);
            
            [LoggerMessage(LogLevel.Critical, "MessagePump: Stopping receiving of messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void StoppingReceivingMessages(ILogger logger, Exception ex, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to dispatch message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void FailedToDispatchMessage(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Debug, "MessagePump: Deferring message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void DeferringMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Critical, "MessagePump: Stopping receiving of messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void StoppingReceivingMessages2(ILogger logger, ConfigurationException configurationException, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Deferring message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void DeferringMessage2(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: Failed to map message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void FailedToMapMessage(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Warning, "MessagePump: Failed to release the transform pipeline for message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; the message was mapped successfully and is unaffected")]
            internal static partial void FailedToReleasePipeline(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to dispatch message '{Id}' from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void FailedToDispatchMessage2(ILogger logger, Exception e, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Acknowledge message {Id} read from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void AcknowledgeMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Dispatching message {Id} from {ChannelName} on thread # {ManagementThreadId}")]
            internal static partial void DispatchingMessage(ILogger logger, string id, int managementThreadId, string? channelName);
            
            [LoggerMessage(LogLevel.Warning, "MessagePump: Rejecting message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void RejectingMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Error, "MessagePump: Have tried {RequeueCount} times to handle this message {Id}{OriginalMessageId} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}, dropping message.")]
            internal static partial void DroppingMessage(ILogger logger, int requeueCount, string id, string originalMessageId, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Re-queueing message {Id} from {ManagementThreadId} on thread # {ChannelName} with {RoutingKey}")]
            internal static partial void RequeueingMessage(ILogger logger, string id, int managementThreadId, string? channelName, string routingKey);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to requeue message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void FailedToRequeueMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to acknowledge message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; releasing it for redelivery")]
            internal static partial void FailedToAcknowledgeMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to reject message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; releasing it for redelivery")]
            internal static partial void FailedToRejectMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: Failed to negatively acknowledge message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}; leaving it unacknowledged")]
            internal static partial void FailedToNackMessage(ILogger logger, Exception exception, string id, string? channelName, string routingKey, int managementThreadId);
            
            [LoggerMessage(LogLevel.Debug, "MessagePump: Translate message {Id} on thread # {ManagementThreadId}")]
            internal static partial void TranslateMessage(ILogger logger, string id, int managementThreadId);
            
            [LoggerMessage(LogLevel.Critical, "MessagePump: Unacceptable message limit of {UnacceptableMessageLimit} reached, stopping reading messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void UnacceptableMessageLimitReached(ILogger logger, int unacceptableMessageLimit, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Warning, "MessagePump: Not acknowledging message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void NotAcknowledgingMessage(ILogger logger, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Error, "MessagePump: DontAckAction inner exception for message {Id} from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void DontAckActionInnerException(ILogger logger, Exception ex, string id, string? channelName, string routingKey, int managementThreadId);

            [LoggerMessage(LogLevel.Information, "MessagePump0: Finished running message loop, no longer receiving messages from {ChannelName} with {RoutingKey} on thread # {ManagementThreadId}")]
            internal static partial void FinishedRunningMessageLoop(ILogger logger, string? channelName, string routingKey, int managementThreadId);
        }
    }
}

