#region Licence
/* The MIT License (MIT)
Copyright © 2015 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Threading;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Inbox.Exceptions;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Inbox.Handlers
{
    /// <summary>
    /// Class CommandSourcingHandler.
    /// Used with the Event Sourcing pattern that stores the commands that we send to handlers for replay. 
    /// http://martinfowler.com/eaaDev/EventSourcing.html
    /// Note that without a mechanism to prevent raising events from commands the danger of replay is that if events are raised downstream that are not idempotent then replay can have undesired effects.
    /// A mitigation is not to record inputs, only changes of state to the model and replay those. Of course it is possible that publishing events is desirable.
    /// To distinguish the variants the approach is now properly Event Sourcing (because it captures events that occur because of the Command) and the Fowler
    /// approach is typically called Command Sourcing.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public partial class UseInboxHandler<T> : RequestHandler<T> where T: class, IRequest
    {
        private static readonly ILogger s_logger= ApplicationLogging.CreateLogger<UseInboxHandler<T>>();

        // Set once, process-wide, the first time a custom IRequestContext disables Replay, to keep the warning
        // out of the hot path. A benign race may let it log a couple of extra times under concurrent first-hits.
        // 0 = not yet warned, 1 = warned; an int rather than a bool because Interlocked.CompareExchange has no
        // bool overload.
        private static int s_warnedAboutCustomContext;

        private readonly IAmAnInboxSync _inbox;
        private readonly IAmACausationTrackingOutbox? _outbox;
        private bool _onceOnly;
        private string? _contextKey;
        private OnceOnlyAction _onceOnlyAction;

        /// <summary>
        /// Initializes a new instance of the <see cref="RequestHandler{TRequest}" /> class.
        /// </summary>
        /// <param name="inbox">The store for commands that pass into the system</param>
        /// <param name="outbox">An optional causation-tracking outbox, used to replay messages when a duplicate is
        /// seen and <see cref="OnceOnlyAction.Replay"/> is configured. Resolved from DI when registered.</param>
        public UseInboxHandler(IAmAnInboxSync inbox, IAmACausationTrackingOutbox? outbox = null)
        {
            _inbox = inbox;
            _outbox = outbox;
        }
        
        public override void InitializeFromAttributeParams(params object?[] initializerList)
        {
            _onceOnly = (bool?) initializerList[0] ?? false;
            _contextKey = (string?)initializerList[1];
            _onceOnlyAction = (OnceOnlyAction?)initializerList[2] ?? OnceOnlyAction.Throw;
            
            base.InitializeFromAttributeParams(initializerList);
        }

        /// <summary>
        /// Logs the command we received to the inbox.
        /// If the Once Only flag is set, it will reject commands that it has already seen from the pipeline
        /// </summary>
        /// <param name="request">The command that we want to store.</param>
        /// <returns>The parameter to allow request handlers to be chained together in a pipeline</returns>
        public override T Handle(T request)
        {
            if (_contextKey is null)
                throw new ArgumentException("ContextKey must be set before Handling");

            var requestContext = ResolveRequestContext();

            if (!requestContext.Bag.ContainsKey(RequestContextBagNames.CausationId))
                requestContext.Bag[RequestContextBagNames.CausationId] = request.Id.Value;

            var span = Context?.Span;
            using var claim = _onceOnly ? new InboxClaim(_inbox, request, _contextKey, Context) : null;

            if (claim is not null && ShouldSkipHandling(request, requestContext, span, claim))
                return request;

            var handledCommand = base.Handle(request);
            Log.WritingCommandToTheInbox(s_logger, request.Id.Value);
            _inbox.Add(request, _contextKey, requestContext);

            WriteInboxEvent(span, request, "UseInboxHandler Add");
            return handledCommand;
        }

        private bool ShouldSkipHandling(T request, RequestContext requestContext, Activity? span, InboxClaim claim)
        {
            Log.CheckingIfCommandHasAlreadyBeenSeen(s_logger, request.Id.Value);
            if (!claim.IsOwner)
            {
                WriteInboxEvent(span, request, "UseInboxHandler Duplicate In Flight");
                if (claim.CanWait(_onceOnlyAction, s_logger))
                    claim.WaitForTurn();

                if (!claim.IsOwner)
                {
                    if (_onceOnlyAction == OnceOnlyAction.Replay)
                        WriteReplayEvent(span, request, null, false);
                    return true;
                }
            }

            if (!_inbox.Exists<T>(request.Id.Value, _contextKey!, requestContext))
                return false;

            switch (_onceOnlyAction)
            {
                case OnceOnlyAction.Throw:
                    Log.CommandHasAlreadyBeenSeenAsDebug(s_logger, request.Id.Value);
                    WriteInboxEvent(span, request, "UseInboxHandler Duplicate Throw");
                    throw new OnceOnlyException($"A command with id {request.Id} has already been handled");

                case OnceOnlyAction.Warn:
                    Log.CommandHasAlreadyBeenSeenAsWarning(s_logger, request.Id.Value);
                    WriteInboxEvent(span, request, "UseInboxHandler Duplicate Warn");
                    return true;

                case OnceOnlyAction.Replay:
                    Log.CommandHasAlreadyBeenSeenReplayingOutbox(s_logger, request.Id.Value);
                    var (causationId, replayed) = ReplayCausation(request, requestContext);
                    WriteReplayEvent(span, request, causationId, replayed);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Resolves the <see cref="RequestContext"/> to use for this pipeline step.
        /// </summary>
        /// <remarks>
        /// Prefer the shared pipeline context so the causation id we stamp flows to the outbox Add. A custom
        /// <see cref="IAmARequestContextFactory"/> may supply a context that is not a <see cref="RequestContext"/>;
        /// in that case fall back to a fresh context carrying <see cref="Activity.Current"/> — matching the
        /// pre-feature behaviour for the Throw/Warn/Add inbox paths (causation tracking then degrades to a no-op
        /// for Replay).
        /// </remarks>
        private RequestContext ResolveRequestContext()
        {
            if (Context is RequestContext requestContext)
                return requestContext;

            // Silent replay degradation is a PITA to diagnose, so warn (once) when a custom context means
            // Replay cannot flow the causation id to the outbox and will therefore be a no-op.
            if (_onceOnlyAction is OnceOnlyAction.Replay && Interlocked.CompareExchange(ref s_warnedAboutCustomContext, 1, 0) == 0)
            {
                Log.CustomContextDisablesReplay(s_logger);
            }

            return new RequestContext { Span = Activity.Current };
        }

        /// <summary>
        /// Replays the outbox messages produced under the original handling of a now-duplicate command.
        /// </summary>
        /// <remarks>
        /// Replay is a no-op unless the inbox tracks causation and a causation-tracking outbox is registered,
        /// so both a missing causation id and an outbox whose live schema lacks causation tracking are reported
        /// as "nothing replayed".
        /// </remarks>
        /// <param name="request">The duplicate request that triggered the replay.</param>
        /// <param name="requestContext">The resolved pipeline context carrying the causation id.</param>
        /// <returns>The causation id whose messages were replayed (or <c>null</c> if none was found), and whether
        /// the outbox actually performed the replay.</returns>
        private (string? causationId, bool replayed) ReplayCausation(T request, RequestContext requestContext)
        {
            if (_inbox is not IAmACausationTrackingInbox trackingInbox || _outbox is null)
                return (null, false);

            var causationId = trackingInbox.GetCausationId(request.Id.Value, _contextKey!, requestContext);
            if (causationId is null)
                return (null, false);

            return (causationId, _outbox.ReplayCausation(causationId, requestContext));
        }

        /// <summary>
        /// Writes a telemetry event to the pipeline span recording that a duplicate command triggered an outbox replay.
        /// </summary>
        /// <remarks>
        /// The event is only written when there is a span to write to and the configured
        /// <see cref="InstrumentationOptions"/> for the pipeline include <see cref="InstrumentationOptions.Brighter"/>.
        /// </remarks>
        /// <param name="span">The pipeline <see cref="Activity"/> captured before the replay, or <c>null</c> if there is no span.</param>
        /// <param name="request">The duplicate request that triggered the replay.</param>
        /// <param name="causationId">The causation id whose outbox messages were replayed, if one was found.</param>
        /// <param name="replayed"><c>true</c> if the outbox actually performed the replay; <c>false</c> if it was a
        /// no-op (no causation id found, or the outbox schema does not support causation tracking).</param>
        private void WriteReplayEvent(Activity? span, T request, string? causationId, bool replayed)
        {
            if (span is null || Context is null || !Context.InstrumentationOptions.HasFlag(InstrumentationOptions.Brighter))
                return;

            var tags = new ActivityTagsCollection
            {
                { BrighterSemanticConventions.RequestId, request.Id.Value },
                { BrighterSemanticConventions.CausationId, causationId }
            };

            // Distinguish "replayed a causation's messages" from "nothing replayed". Nothing is replayed when no
            // causation id was found, or when the outbox no-ops because its live schema lacks causation tracking
            // (the "inbox migrated, outbox not" mixed state). Either way the event records a skip, so operators
            // don't read it as a successful replay when the outbox was never asked to (or could not) resend.
            var eventName = causationId is null || !replayed
                ? "UseInboxHandler Duplicate Replay Skipped"
                : "UseInboxHandler Duplicate Replay";

            span.AddEvent(new ActivityEvent(eventName, DateTimeOffset.UtcNow, tags));
        }

        /// <summary>
        /// Writes a telemetry event to the pipeline span recording the outcome of handling a command (Add, Throw, or Warn).
        /// </summary>
        /// <remarks>
        /// The event is only written when there is a span to write to and the configured
        /// <see cref="InstrumentationOptions"/> for the pipeline include <see cref="InstrumentationOptions.Brighter"/>.
        /// </remarks>
        /// <param name="span">The pipeline <see cref="Activity"/>, or <c>null</c> if there is no span.</param>
        /// <param name="request">The request being handled.</param>
        /// <param name="eventName">The name of the telemetry event to write.</param>
        private void WriteInboxEvent(Activity? span, T request, string eventName)
        {
            if (span is null || Context is null || !Context.InstrumentationOptions.HasFlag(InstrumentationOptions.Brighter))
                return;

            var tags = new ActivityTagsCollection
            {
                { BrighterSemanticConventions.RequestId, request.Id.Value }
            };

            span.AddEvent(new ActivityEvent(eventName, DateTimeOffset.UtcNow, tags));
        }

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Debug, "Checking if command {Id} has already been seen")]
            public static partial void CheckingIfCommandHasAlreadyBeenSeen(ILogger logger, string id);

            [LoggerMessage(LogLevel.Debug, "Command {Id} has already been seen")]
            public static partial void CommandHasAlreadyBeenSeenAsDebug(ILogger logger, string id);

            [LoggerMessage(LogLevel.Warning, "Command {Id} has already been seen")]
            public static partial void CommandHasAlreadyBeenSeenAsWarning(ILogger logger, string id);

            [LoggerMessage(LogLevel.Debug, "Command {Id} has already been seen; replaying its outbox messages")]
            public static partial void CommandHasAlreadyBeenSeenReplayingOutbox(ILogger logger, string id);

            [LoggerMessage(LogLevel.Debug, "Writing command {Id} to the Inbox")]
            public static partial void WritingCommandToTheInbox(ILogger logger, string id);

            [LoggerMessage(LogLevel.Warning, "A custom IRequestContext (not a RequestContext) was supplied; the causation id cannot flow to downstream handlers, so OnceOnlyAction.Replay will be a no-op")]
            public static partial void CustomContextDisablesReplay(ILogger logger);
        }
    }
}

