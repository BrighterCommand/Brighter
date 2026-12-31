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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter
{
    /// <summary>
    /// We use attributes to allow you to mix in behaviours when message mapping such as offloading large payloads via a claim check or
    /// encrypting PII content. Because CSharp has single-inheritance, we can't build these in a re-usable fashion via inheritance, and
    /// instead of forcing you to use DI to pull in those behaviors, we offer the option to use an attribute to mark up your message transform
    /// with suitable changes.
    /// We run a <see cref="WrapWithAttribute"/> after the message mapper converts from an <see cref="IRequest"/>.
    /// We run a <see cref="UnwrapWithAttribute"/> before the message mapper converts to a <see cref="IRequest"/>.
    /// You handle translation between <see cref="IRequest"/> and <see cref="Message"/> in your <see cref="IAmAMessageMapper{TRequest}"/>
    /// </summary>
    public partial class TransformPipelineBuilder
    {
        private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<TransformPipelineBuilder>();
        private readonly IAmAMessageMapperRegistry _mapperRegistry;

        private readonly IAmAMessageTransformerFactory _messageTransformerFactory;
        private readonly InstrumentationOptions _instrumentationOptions;

        //GLOBAL! Cache of message mapper transform attributes. This will not be recalculated post start up. Method to clear cache below (if a broken test brought you here).
        //materialised (sorted once at insertion) rather than a lazy IOrderedEnumerable: the cached value is
        //enumerated more than once per build (BuildTransformPipeline plus the Find*.Any() ignored-attribute
        //check) and on every message, so a lazy OrderByDescending would re-run the sort each time
        private static readonly ConcurrentDictionary<Type, WrapWithAttribute[]> s_wrapTransformsMemento = new();
        private static readonly ConcurrentDictionary<Type, UnwrapWithAttribute[]> s_unWrapTransformsMemento = new();

        /// <summary>
        /// Creates an instance of a transform pipeline builder.
        /// To avoid introducing a breaking interface for v9 we allow the transform factory to be optional,
        /// so that it can be optional in a CommandProcessor constructor, and not make a breaking change to the interface.
        /// In this case, transform pipelines mimic v9 behaviour and just run the mapper  and not any transforms
        /// To avoid silent failure, we warn on this.
        /// </summary>
        /// <param name="mapperRegistry">The message mapper registry, cannot be null</param>
        /// <param name="messageTransformerFactory">The transform factory, can be null</param>
        /// <param name="instrumentationOptions">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
        /// <exception cref="ConfigurationException">Throws a configuration exception on a null mapperRegistry</exception>
        public TransformPipelineBuilder(
            IAmAMessageMapperRegistry mapperRegistry, 
            IAmAMessageTransformerFactory messageTransformerFactory,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.All
            )
        {
            _mapperRegistry = mapperRegistry ??
                              throw new ConfigurationException("TransformPipelineBuilder expected a Message Mapper Registry but none supplied");

            _messageTransformerFactory = messageTransformerFactory;
            _instrumentationOptions = instrumentationOptions;
        }

        /// <summary>
        /// Builds a pipeline.
        /// Anything marked with <see cref="WrapWithAttribute"/> will run before the <see cref="IAmAMessageMapper{TRequest}"/>
        /// </summary>
        /// <typeparam name="TRequest">The type of the request</typeparam>
        /// <returns></returns>
        public WrapPipeline<TRequest> BuildWrapPipeline<TRequest>() where TRequest : class, IRequest
        {
            Lease<IAmAMessageMapper<TRequest>>? messageMapperLease = null;
            IEnumerable<Lease<IAmAMessageTransform>>? transformLeases = null;
            WrapPipeline<TRequest>? pipeline = null;
            IAmAScope? scope = null;
            try
            {
                scope = CreatePipelineScope();
                messageMapperLease = FindMessageMapper<TRequest>(scope);

                transformLeases = BuildTransformPipeline<TRequest>(FindWrapTransforms(messageMapperLease.Instance), scope);

                pipeline = new WrapPipeline<TRequest>(messageMapperLease, _messageTransformerFactory, transformLeases, _instrumentationOptions, _mapperRegistry, scope);

                Log.NewWrapPipelineCreated(s_logger, typeof(TRequest).Name, TraceWrapPipeline(pipeline));

                var unwraps = FindUnwrapTransforms(messageMapperLease.Instance);
                if (unwraps.Any())
                {
                    Log.UnwrapAttributesOnMapToMessageMethodIgnored(s_logger, typeof(TRequest).Name, TraceWrapPipeline(pipeline));
                }

                return pipeline;
            }
            catch (AmbientScopeSourceException ambientEx)
            {
                CleanUpQuietly(pipeline, transformLeases, messageMapperLease, scope);
                ExceptionDispatchInfo.Capture(ambientEx.InnerException!).Throw();
                throw; // unreachable - satisfies the compiler
            }
            catch (Exception e)
            {
                //nothing was returned to the caller to take ownership of the mapper and transforms, so
                //release them here rather than leak them. Cleanup may throw (Release/Dispose surface
                //exceptions), so guard it: a disposal failure must not mask the configuration error
                //the caller needs to see.
                CleanUpQuietly(pipeline, transformLeases, messageMapperLease, scope);
                throw new ConfigurationException("Error building wrap pipeline for outgoing message, see inner exception for details", e);
            }
        }

        /// <summary>
        /// Builds a pipeline.
        /// Anything marked with <see cref="UnwrapWithAttribute"/> will run after the <see cref="IAmAMessageMapper{TRequest}"/>
        /// </summary>
        /// <typeparam name="TRequest">The type of the request</typeparam>
        /// <returns></returns>
        public UnwrapPipeline<TRequest> BuildUnwrapPipeline<TRequest>() where TRequest : class, IRequest
        {
            Lease<IAmAMessageMapper<TRequest>>? messageMapperLease = null;
            IEnumerable<Lease<IAmAMessageTransform>>? transformLeases = null;
            UnwrapPipeline<TRequest>? pipeline = null;
            IAmAScope? scope = null;
            try
            {
                scope = CreatePipelineScope();
                messageMapperLease = FindMessageMapper<TRequest>(scope);

                transformLeases = BuildTransformPipeline<TRequest>(FindUnwrapTransforms(messageMapperLease.Instance), scope);

                pipeline = new UnwrapPipeline<TRequest>(transformLeases, _messageTransformerFactory, messageMapperLease, _mapperRegistry, scope);

                Log.NewUnwrapPipelineCreated(s_logger, typeof(TRequest).Name, TraceUnwrapPipeline(pipeline));

                var wraps = FindWrapTransforms(messageMapperLease.Instance);
                if (wraps.Any())
                {
                    Log.WrapAttributesOnMapToRequestMethodIgnored(s_logger, typeof(TRequest).Name, TraceUnwrapPipeline(pipeline));
                }

                return pipeline;
            }
            catch (AmbientScopeSourceException ambientEx)
            {
                CleanUpQuietly(pipeline, transformLeases, messageMapperLease, scope);
                ExceptionDispatchInfo.Capture(ambientEx.InnerException!).Throw();
                throw; // unreachable - satisfies the compiler
            }
            catch (Exception e)
            {
                //nothing was returned to the caller to take ownership of the mapper and transforms, so
                //release them here rather than leak them. Cleanup may throw (Release/Dispose surface
                //exceptions), so guard it: a disposal failure must not mask the configuration error
                //the caller needs to see.
                CleanUpQuietly(pipeline, transformLeases, messageMapperLease, scope);
                throw new ConfigurationException("Error building unwrap pipeline for outgoing message, see inner exception for details", e);
            }
        }

        public bool HasPipeline<TRequest>() where TRequest : class, IRequest
            //resolve the mapper type rather than create an instance: this runs once per message and only
            //answers "is there a pipeline?", so there is nothing to release and no probe to leak
            => _mapperRegistry.ResolveMapperInfo(typeof(TRequest)).MapperType is not null;

        private IEnumerable<Lease<IAmAMessageTransform>> BuildTransformPipeline<TRequest>(IEnumerable<TransformAttribute> transformAttributes, IAmAScope? scope)
            where TRequest : class, IRequest
        {
            var transforms = new List<Lease<IAmAMessageTransform>>();

            //Allowed to be null to avoid breaking v9 interfaces
            if (_messageTransformerFactory is null)
            {
                int i = transformAttributes.Count();
                if (i > 0)
                    Log.NoMessageTransformerFactoryConfigured(s_logger, i);

                return transforms;
            }

            try
            {
                transformAttributes.Each((attribute) =>
                {
                    var transformerLease = new TransformerFactory<TRequest>(attribute, _messageTransformerFactory).CreateMessageTransformer(scope);
                    transforms.Add(transformerLease);
                });
            }
            catch (Exception)
            {
                //a transform later in the pipeline failed to build; we own every transform created
                //before it, so release them rather than leak them before the error propagates. No
                //pipeline was constructed to take ownership of them.
                ReleaseTransforms(transforms);
                throw;
            }

            return transforms;
        }

        //Releases transforms back to the factory. Used to clean up a partially-built pipeline; a no-op
        //when no transformer factory was supplied (v9 compatibility), because none were created.
        private void ReleaseTransforms(IEnumerable<Lease<IAmAMessageTransform>> transformLeases)
        {
            if (_messageTransformerFactory is null) return;

            //release every transform even when one Release throws: on the failed-build path no pipeline
            //owns these transforms and no finalizer retries, so skipping the rest would leak their DI
            //scopes permanently. Swallow each failure so it neither skips a later transform nor masks the
            //build error the caller rethrows.
            foreach (var transformLease in transformLeases)
            {
                try { _messageTransformerFactory.Release(transformLease); }
                catch (Exception releaseException) { Log.FailedToReleaseTransform(s_logger, releaseException); }
            }
        }

        //Releases the resources created for a pipeline whose build failed before it was returned to the
        //caller. If the pipeline was constructed it owns the mapper, transforms and scope, so disposing
        //it releases all three exactly once (and suppresses its finalizer); otherwise we release
        //whatever we built directly. BuildTransformPipeline releases its own partial list when it
        //throws, so transforms is only non-null here when it returned successfully. The scope is
        //released in a finally around the lease releases, not as a trailing statement after them: a
        //throwing mapper Release (unguarded, unlike ReleaseTransforms) would otherwise skip it and leak
        //the scope this step exists to reclaim.
        private void CleanUpAfterFailedBuild<TRequest>(
            TransformPipeline<TRequest>? pipeline,
            IEnumerable<Lease<IAmAMessageTransform>>? transformLeases,
            Lease<IAmAMessageMapper<TRequest>>? messageMapperLease,
            IAmAScope? scope)
            where TRequest : class, IRequest
        {
            if (pipeline is not null)
            {
                pipeline.Dispose();
                return;
            }

            try
            {
                if (transformLeases is not null) ReleaseTransforms(transformLeases);
                if (messageMapperLease is not null) _mapperRegistry.Release(messageMapperLease);
            }
            finally
            {
                //logged and swallowed here, rather than left to the outer CleanUpQuietly guard, so this
                //event writes exactly one Error record and not also a Warning for the same failure
                try { scope?.Dispose(); }
                catch (Exception disposalException)
                {
                    Log.FailedToDisposePipelineScopeAfterFailedBuild(s_logger, typeof(TRequest).Name, disposalException);
                }
            }
        }

        //Cleanup may throw (Release/Dispose surface exceptions), so this guards it: a disposal failure
        //must not mask the configuration error the caller of a failed build needs to see.
        private void CleanUpQuietly<TRequest>(
            TransformPipeline<TRequest>? pipeline,
            IEnumerable<Lease<IAmAMessageTransform>>? transformLeases,
            Lease<IAmAMessageMapper<TRequest>>? messageMapperLease,
            IAmAScope? scope)
            where TRequest : class, IRequest
        {
            try { CleanUpAfterFailedBuild(pipeline, transformLeases, messageMapperLease, scope); }
            catch (Exception cleanupException) { Log.FailedToCleanUpAfterFailedBuild(s_logger, cleanupException); }
        }

        /// <summary>
        /// Describes the transform pipeline for a given request type using reflection only —
        /// no mappers or transforms are instantiated. Uses <see cref="MessageMapperRegistry.ResolveMapperInfo"/>
        /// and <see cref="MapperMethodDiscovery"/> to inspect attributes.
        /// </summary>
        /// <param name="mapperRegistry">The message mapper registry to resolve mapper types from.</param>
        /// <param name="requestType">The request type to describe transforms for.</param>
        /// <returns>A <see cref="TransformPipelineDescription"/>, or null if no mapper is registered.</returns>
        public static TransformPipelineDescription? DescribeTransforms(
            MessageMapperRegistry mapperRegistry, Type requestType)
            => DescribeTransforms(mapperRegistry, requestType, includeAsync: false);

        /// <summary>
        /// Describes the transform pipeline for a given request type using reflection only —
        /// no mappers or transforms are instantiated. When <paramref name="includeAsync"/> is
        /// <c>true</c>, the transforms declared by the async-resolved mapper are unioned with those
        /// of the sync-resolved mapper (de-duplicated by transformer type and step), so a request
        /// type served only by an async mapper is still described.
        /// </summary>
        /// <param name="mapperRegistry">The message mapper registry to resolve mapper types from.</param>
        /// <param name="requestType">The request type to describe transforms for.</param>
        /// <param name="includeAsync">Whether to also include the async-resolved mapper's transforms.</param>
        /// <returns>A <see cref="TransformPipelineDescription"/>, or null if no mapper (sync or async) is registered.</returns>
        public static TransformPipelineDescription? DescribeTransforms(
            MessageMapperRegistry mapperRegistry, Type requestType, bool includeAsync)
        {
            var (syncMapperType, syncIsDefault) = mapperRegistry.ResolveMapperInfo(requestType);
            var (asyncMapperType, asyncIsDefault) = includeAsync
                ? mapperRegistry.ResolveAsyncMapperInfo(requestType)
                : ((Type?)null, false);

            if (syncMapperType is null && asyncMapperType is null)
                return null;

            var wrapTransforms = UnionTransformSteps(
                DescribeSteps(syncMapperType, type => MapperMethodDiscovery.FindMapToMessage(type, requestType), method => method.GetOtherWrapsInPipeline()),
                DescribeSteps(asyncMapperType, type => MapperMethodDiscovery.FindMapToMessageAsync(type, requestType), method => method.GetOtherWrapsInPipeline()));

            var unwrapTransforms = UnionTransformSteps(
                DescribeSteps(syncMapperType, MapperMethodDiscovery.FindMapToRequest, method => method.GetOtherUnwrapsInPipeline()),
                DescribeSteps(asyncMapperType, MapperMethodDiscovery.FindMapToRequestAsync, method => method.GetOtherUnwrapsInPipeline()));

            var mapperType = syncMapperType ?? asyncMapperType!;
            var isDefault = AllResolvedMappersAreDefault(syncMapperType, syncIsDefault, asyncMapperType, asyncIsDefault);

            return new TransformPipelineDescription(mapperType, isDefault, wrapTransforms, unwrapTransforms);
        }

        /// <summary>
        /// Describes the transforms of each mapper registered for a request type, using reflection only —
        /// no mappers or transforms are instantiated. The sync and async mappers are described separately,
        /// because only the steps of one mapper run together: use this to compare the order of steps, and
        /// <see cref="DescribeTransforms(MessageMapperRegistry, Type, bool)"/> to list every declared transform.
        /// </summary>
        /// <param name="mapperRegistry">The message mapper registry to resolve mapper types from.</param>
        /// <param name="requestType">The request type to describe transforms for.</param>
        /// <returns>One <see cref="TransformPipelineDescription"/> for the sync mapper and one for the async
        /// mapper, leaving out either that is not registered. Steps are in the order they run, highest first.</returns>
        public static IReadOnlyList<TransformPipelineDescription> DescribeTransformsByMapper(
            MessageMapperRegistry mapperRegistry, Type requestType)
        {
            var descriptions = new List<TransformPipelineDescription>();

            var (syncMapperType, syncIsDefault) = mapperRegistry.ResolveMapperInfo(requestType);
            if (syncMapperType is not null)
                descriptions.Add(new TransformPipelineDescription(
                    syncMapperType,
                    syncIsDefault,
                    InRunOrder(DescribeSteps(syncMapperType, type => MapperMethodDiscovery.FindMapToMessage(type, requestType), method => method.GetOtherWrapsInPipeline())),
                    InRunOrder(DescribeSteps(syncMapperType, MapperMethodDiscovery.FindMapToRequest, method => method.GetOtherUnwrapsInPipeline()))));

            var (asyncMapperType, asyncIsDefault) = mapperRegistry.ResolveAsyncMapperInfo(requestType);
            if (asyncMapperType is not null)
                descriptions.Add(new TransformPipelineDescription(
                    asyncMapperType,
                    asyncIsDefault,
                    InRunOrder(DescribeSteps(asyncMapperType, type => MapperMethodDiscovery.FindMapToMessageAsync(type, requestType), method => method.GetOtherWrapsInPipeline())),
                    InRunOrder(DescribeSteps(asyncMapperType, MapperMethodDiscovery.FindMapToRequestAsync, method => method.GetOtherUnwrapsInPipeline()))));

            return descriptions;
        }

        // The description is "from the default mapper" only when every mapper that contributed to it is a default;
        // if any custom mapper resolved (e.g. an async-only registration while the sync side falls back to the
        // default), its transforms must still be evaluated.
        private static bool AllResolvedMappersAreDefault(
            Type? syncMapperType, bool syncIsDefault, Type? asyncMapperType, bool asyncIsDefault)
            => (syncMapperType is null || syncIsDefault) && (asyncMapperType is null || asyncIsDefault);

        private static List<TransformStepDescription> DescribeSteps(
            Type? mapperType,
            Func<Type, MethodInfo?> findMapperMethod,
            Func<MethodInfo, IEnumerable<TransformAttribute>> getTransforms)
        {
            var mapperMethod = mapperType is null ? null : findMapperMethod(mapperType);
            return mapperMethod is null
                ? new List<TransformStepDescription>()
                : getTransforms(mapperMethod)
                    .Select(transform => new TransformStepDescription(
                        transform.GetType(), transform.GetHandlerType(), transform.Step))
                    .ToList();
        }

        private static List<TransformStepDescription> InRunOrder(IEnumerable<TransformStepDescription> steps)
            => steps.OrderByDescending(step => step.Step).ToList();

        private static List<TransformStepDescription> UnionTransformSteps(
            IEnumerable<TransformStepDescription> syncSteps, IEnumerable<TransformStepDescription> asyncSteps)
            => syncSteps.Concat(asyncSteps)
                .GroupBy(step => (step.TransformType, step.Step))
                .Select(group => group.First())
                .OrderByDescending(step => step.Step)
                .ToList();

        public static void ClearPipelineCache()
        {
            s_wrapTransformsMemento.Clear();
            s_unWrapTransformsMemento.Clear();
        }

        private Lease<IAmAMessageMapper<TRequest>> FindMessageMapper<TRequest>(IAmAScope? scope) where TRequest : class, IRequest
        {
            var messageMapperLease = _mapperRegistry.Get<TRequest>(scope);
            if (messageMapperLease == null) throw new InvalidOperationException(string.Format("Could not find mapper for {0}. Hint: did you set MessagePumpType.Reactor on the subscription to match the mapper type?", typeof(TRequest).Name));
            return messageMapperLease;
        }

        //asks the mapper registry first — the mapper is the mandatory half of a transform pipeline — then
        //the transformer factory, which is allowed to be null (the v9 compatibility path), and returns the
        //first non-null handle offered, or null if neither offers one
        private IAmAScope? CreatePipelineScope() =>
            _mapperRegistry.CreatePipelineScope() ?? _messageTransformerFactory?.CreatePipelineScope();

        private WrapWithAttribute[] FindWrapTransforms<T>(IAmAMessageMapper<T> messageMapper) where T : class, IRequest
        {
            var key = messageMapper.GetType();
            if (!s_wrapTransformsMemento.TryGetValue(key, out WrapWithAttribute[]? transformAttributes))
            {
                transformAttributes = FindMapToMessage(messageMapper)
                    .GetOtherWrapsInPipeline()
                    .OrderByDescending(attribute => attribute.Step)
                    .ToArray();

                s_wrapTransformsMemento.TryAdd(key, transformAttributes);
            }

            return transformAttributes;
        }

        private UnwrapWithAttribute[] FindUnwrapTransforms<T>(IAmAMessageMapper<T> messageMapper) where T : class, IRequest
        {
            var key = messageMapper.GetType();
            if (!s_unWrapTransformsMemento.TryGetValue(key, out UnwrapWithAttribute[]? transformAttributes))
            {
                transformAttributes = FindMapToRequest(messageMapper)
                    .GetOtherUnwrapsInPipeline()
                    .OrderByDescending(attribute => attribute.Step)
                    .ToArray();

                s_unWrapTransformsMemento.TryAdd(key, transformAttributes);
            }

            return transformAttributes;
        }

        private MethodInfo FindMapToMessage<TRequest>(IAmAMessageMapper<TRequest> messageMapper) where TRequest : class, IRequest
            => MapperMethodDiscovery.FindMapToMessage(messageMapper.GetType(), typeof(TRequest))
               ?? throw new ConfigurationException($"No MapToMessage method found on mapper '{messageMapper.GetType().Name}' for request type '{typeof(TRequest).Name}'");

        private MethodInfo FindMapToRequest<TRequest>(IAmAMessageMapper<TRequest> messageMapper) where TRequest : class, IRequest
            => MapperMethodDiscovery.FindMapToRequest(messageMapper.GetType())
               ?? throw new ConfigurationException($"No MapToRequest method found on mapper '{messageMapper.GetType().Name}'");

        private TransformPipelineTracer TraceWrapPipeline<TRequest>(WrapPipeline<TRequest> pipeline) where TRequest : class, IRequest
        {
            var pipelineTracer = new TransformPipelineTracer();
            pipeline.DescribePath(pipelineTracer);
            return pipelineTracer;
        }

        private TransformPipelineTracer TraceUnwrapPipeline<TRequest>(UnwrapPipeline<TRequest> pipeline) where TRequest : class, IRequest
        {
            var pipelineTracer = new TransformPipelineTracer();
            pipeline.DescribePath(pipelineTracer);
            return pipelineTracer;
        }
        
        private static partial class Log
        {
            [LoggerMessage(LogLevel.Debug, "New wrap pipeline created for: {Message} of {Pipeline}")]
            public static partial void NewWrapPipelineCreated(ILogger logger, string message, TransformPipelineTracer pipeline);

            [LoggerMessage(LogLevel.Debug, "Unwrap attributes on MapToMessage method for mapper of: {Message} in {Pipeline}, will be ignored")]
            public static partial void UnwrapAttributesOnMapToMessageMethodIgnored(ILogger logger, string message, TransformPipelineTracer pipeline);
            
            [LoggerMessage(LogLevel.Debug, "New unwrap pipeline created for: {Message} of {Pipeline}")]
            public static partial void NewUnwrapPipelineCreated(ILogger logger, string message, TransformPipelineTracer pipeline);

            [LoggerMessage(LogLevel.Debug, "Wrap attributes on MapToRequest method for mapper of: {Message} in {Pipeline}, will be ignored")]
            public static partial void WrapAttributesOnMapToRequestMethodIgnored(ILogger logger, string message, TransformPipelineTracer pipeline);

            [LoggerMessage(LogLevel.Warning, "No message transformer factory configured, so no transforms will be created but {TransformCount} configured")]
            public static partial void NoMessageTransformerFactoryConfigured(ILogger logger, int transformCount);

            [LoggerMessage(LogLevel.Warning, "Failed to release resources while cleaning up after a failed pipeline build; the build error is preserved and rethrown. A repeated failure here points at a mapper/transform Release or Dispose that throws.")]
            public static partial void FailedToCleanUpAfterFailedBuild(ILogger logger, Exception exception);

            [LoggerMessage(LogLevel.Error, "Failed to dispose the pipeline scope while cleaning up a failed build for {RequestType}; the build error is preserved and rethrown. The pipeline never existed, so no artefact resolved through the scope survives it.")]
            public static partial void FailedToDisposePipelineScopeAfterFailedBuild(ILogger logger, string requestType, Exception exception);

            [LoggerMessage(LogLevel.Warning, "Failed to release a transform while cleaning up a partially-built pipeline; releasing the remaining transforms. A repeated failure here points at a transform Release or Dispose that throws.")]
            public static partial void FailedToReleaseTransform(ILogger logger, Exception exception);
        }
    }
}

