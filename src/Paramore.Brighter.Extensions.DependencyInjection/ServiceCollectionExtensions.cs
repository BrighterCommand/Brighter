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
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Paramore.Brighter.FeatureSwitch;
using Paramore.Brighter.Logging;
using System.Text.Json;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Transforms.Storage;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;

namespace Paramore.Brighter.Extensions.DependencyInjection
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Will add Brighter into the .NET IoC Container - ServiceCollection
        /// Registers the following with the service collection :-
        ///  - BrighterOptions - how should we configure Brighter
        ///  - Feature Switch Registry - optional if features switch support is desired
        ///  - SubscriberRegistry - what handlers subscribe to what requests
        ///  - MapperRegistry - what mappers translate what messages
        /// </summary>
        /// <param name="services">The collection of services that we want to add registrations to</param>
        /// <param name="configure">A callback that defines what options to set when Brighter is built</param>
        /// <returns>A builder that can be used to populate the IoC container with handlers and mappers by inspection
        /// - used by built in factory from CommandProcessor</returns>
        /// <exception cref="ArgumentNullException">Thrown if we have no IoC provided ServiceCollection</exception>
        public static IBrighterBuilder AddBrighter(
            this IServiceCollection services,
            Action<BrighterOptions>? configure = null)
        {
            if (services == null)
                throw new ArgumentNullException(nameof(services));

            // Register with Options pattern for extensibility (PostConfigure support)
            services.AddOptions<BrighterOptions>();
            if (configure != null)
                services.Configure(configure);

            return BrighterHandlerBuilder(
                services,
                sp => sp.GetRequiredService<IOptions<BrighterOptions>>().Value);
        }

        /// <summary>
        /// Will add Brighter into the .NET IoC Container with access to IServiceProvider for runtime configuration.
        /// </summary>
        /// <param name="services">The collection of services</param>
        /// <param name="configure">A callback that receives IServiceProvider and returns configured BrighterOptions</param>
        /// <returns>A builder for further configuration</returns>
        public static IBrighterBuilder AddBrighter(
            this IServiceCollection services,
            Func<IServiceProvider, BrighterOptions> configure)
        {
            if (services == null)
                throw new ArgumentNullException(nameof(services));
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));

            return BrighterHandlerBuilder(
                services,
                configure);
        }

        /// <summary>
        /// This is public so that we can call it from <see cref="ServiceCollectionExtensions.AddServiceActivator"/>
        /// which allows that extension method to be called with a <see cref="ServiceActivatorOptions"/> configuration
        /// that derives from <see cref="BrighterOptions"/>.
        /// DON'T CALL THIS DIRECTLY
        /// Registers the following with the service collection :-
        ///  - BrighterOptions - how should we configure Brighter
        ///  - Feature Switch Registry - optional if features switch support is desired
        ///  - SubscriberRegistry - what handlers subscribe to what requests
        ///  - MapperRegistry - what mappers translate what messages
        ///  - Request Context Factory - how do we create a request context for a pipeline
        /// </summary>
        /// <param name="services">The collection of services that we want to add registrations to</param>
        /// <param name="options"></param>
        /// <returns></returns>
        public static IBrighterBuilder BrighterHandlerBuilder(IServiceCollection services, BrighterOptions options)
        {
            return BrighterHandlerBuilder(
                services,
                _ => options);
        }

        /// <summary>
        /// This is public so that we can call it from <see cref="ServiceCollectionExtensions.AddServiceActivator"/>
        /// which allows that extension method to be called with a <see cref="ServiceActivatorOptions"/> configuration
        /// that derives from <see cref="BrighterOptions"/>.
        /// DON'T CALL THIS DIRECTLY
        /// Registers the following with the service collection :-
        ///  - BrighterOptions - how should we configure Brighter
        ///  - Feature Switch Registry - optional if features switch support is desired
        ///  - SubscriberRegistry - what handlers subscribe to what requests
        ///  - MapperRegistry - what mappers translate what messages
        ///  - Request Context Factory - how do we create a request context for a pipeline
        /// </summary>
        /// <param name="services">The collection of services that we want to add registrations to</param>
        /// <param name="optionsFunc"></param>
        /// <returns></returns>
        public static IBrighterBuilder BrighterHandlerBuilder(
            IServiceCollection services,
            Func<IServiceProvider, BrighterOptions> optionsFunc)
        {
            // Every registration path funnels through here - this is the one place that registers
            // IBrighterOptions, so a registered ScopeAffinityOverride reaches it regardless of path (FR-17)
            RegisterBrighterOptions(services, optionsFunc);

            // ADR 0072 step 5 - the ambient-scope diagnostics singleton, latched per Brighter
            // container (D19). Falls back to a no-op logger when the host never called AddLogging(),
            // so a container-backed factory asking for this singleton cannot fail construction on a
            // host that has no interest in logging at all.
            services.TryAddSingleton(sp => new AmbientScopeDiagnostics(
                (ILogger<AmbientScopeDiagnostics>?)sp.GetService(typeof(ILogger<AmbientScopeDiagnostics>))
                ?? NullLogger<AmbientScopeDiagnostics>.Instance));

            // ADR 0072 step 5 - the per-request-scope artefact cache a borrowed ambient's Scoped
            // resolution routes through, so two pipelines sharing one ambient share one artefact
            // instance rather than one each.
            services.TryAddScoped<ScopedArtefactCache>();

            // DO NOT build intermediate provider - defer all resolution
            // Create registries - they always register as Transient, actual lifetime managed by ServiceProviderHandlerFactory
            var subscriberRegistry = new ServiceCollectionSubscriberRegistry(services);
            services.TryAddSingleton(subscriberRegistry);
            services.TryAddSingleton<IAmASubscriberRegistryInspector>(subscriberRegistry);

            var transformRegistry = new ServiceCollectionTransformerRegistry(services);
            services.TryAddSingleton(transformRegistry);

            var mapperRegistry = new ServiceCollectionMessageMapperRegistryBuilder(services);
            services.TryAddSingleton(mapperRegistry);

            // Defer request context factory resolution
            services.TryAddSingleton<IAmARequestContextFactory>(sp =>
            {
                var options = sp.GetRequiredService<IBrighterOptions>();
                return options.RequestContextFactory;
            });

            // Defer feature switch registry resolution
            // Note: May return null - BuildCommandProcessor uses GetService which handles null gracefully
            services.TryAddSingleton<IAmAFeatureSwitchRegistry>(sp =>
            {
                var options = sp.GetRequiredService<IBrighterOptions>();
                return options.FeatureSwitchRegistry!;
            });

            services.TryAddSingleton<ApplicationLogging.FactoryRegistration>();
            // Install the host's logging factory when the host starts, rather than waiting for the
            // command processor or Dispatcher to be resolved: a hosted service that logs at startup
            // (the outbox sweeper in a producer-only application) would otherwise log through the
            // empty default factory and lose those lines (#4752)
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, BrighterLoggingHostedService>());
            services.TryAdd(new ServiceDescriptor(typeof(IAmACommandProcessor), BuildCommandProcessor, ServiceLifetime.Singleton));

            var builder = new ServiceCollectionBrighterBuilder(
                services,
                subscriberRegistry,
                mapperRegistry,
                transformRegistry,
                null // PolicyRegistry resolved at runtime
            );

            RegisterResiliencePipelineRegistry(builder);
            RegisterEncryptPayloadTransformer(services);

            // Register built-in Brighter handlers, mappers, and transforms from Paramore.Brighter assemblies.
            // This is done here rather than in the constructor so that direct construction of the builder
            // (e.g. in tests) does not force assembly scanning.
            var brighterAssemblies = AppDomain.CurrentDomain.GetAssemblies().Where(a =>
                !a.IsDynamic && a.FullName?.StartsWith("Paramore.Brighter", true, CultureInfo.InvariantCulture) == true)
                .ToArray();

            builder.MapperRegistryFromAssemblies(brighterAssemblies);
            builder.HandlersFromAssemblies(brighterAssemblies, null);
            builder.AsyncHandlersFromAssemblies(brighterAssemblies, null);
            builder.TransformsFromAssemblies(brighterAssemblies);

            // Register InMemorySchedulerFactory as the default using TryAddSingleton.
            // TryAddSingleton ensures these are only registered if no scheduler has been
            // explicitly configured via UseScheduler/UseMessageScheduler (which use AddSingleton).
            var defaultSchedulerFactory = new InMemorySchedulerFactory();
            services.TryAddSingleton<IAmAMessageSchedulerFactory>(defaultSchedulerFactory);
            services.TryAddSingleton<IAmARequestSchedulerFactory>(defaultSchedulerFactory);
            services.TryAddSingleton(provider =>
            {
                var messageSchedulerFactory = provider.GetRequiredService<IAmAMessageSchedulerFactory>();
                var processor = provider.GetRequiredService<IAmACommandProcessor>();
                return messageSchedulerFactory.Create(processor);
            });
            services.TryAddSingleton(provider => (IAmAMessageSchedulerAsync)provider.GetRequiredService<IAmAMessageScheduler>());
            services.TryAddSingleton(provider => (IAmAMessageSchedulerSync)provider.GetRequiredService<IAmAMessageScheduler>());
            services.TryAddSingleton(provider =>
            {
                var command = provider.GetRequiredService<IAmACommandProcessor>();
                var schedulerFactory = provider.GetRequiredService<IAmARequestSchedulerFactory>();
                return schedulerFactory.CreateSync(command);
            });
            services.TryAddSingleton(provider =>
            {
                var command = provider.GetRequiredService<IAmACommandProcessor>();
                var schedulerFactory = provider.GetRequiredService<IAmARequestSchedulerFactory>();
                return schedulerFactory.CreateAsync(command);
            });

            return builder
                .UseExternalLuggageStore<NullLuggageStore>();
        }

        /// <summary>
        /// Registers this path's <see cref="IBrighterOptions"/> descriptor, applying a registered
        /// <see cref="ScopeAffinityOverride"/> to it at first resolution, and records the descriptor's
        /// identity so a validator can later ask whether it is still the effective one - all without
        /// resolving anything here. A no-op where an unkeyed <see cref="IBrighterOptions"/> descriptor
        /// is already registered, so a host that registers its own keeps it.
        /// </summary>
        /// <param name="services">The collection to register into.</param>
        /// <param name="optionsFunc">This registration path's own options factory.</param>
        /// <exception cref="ArgumentNullException"><paramref name="services"/> or
        /// <paramref name="optionsFunc"/> is <see langword="null"/>.</exception>
        private static void RegisterBrighterOptions(
            IServiceCollection services,
            Func<IServiceProvider, BrighterOptions> optionsFunc)
        {
            if (services is null)
                throw new ArgumentNullException(nameof(services));
            if (optionsFunc is null)
                throw new ArgumentNullException(nameof(optionsFunc));

            // TryAddSingleton spelled out, because the descriptor we add has to be one we can hand on:
            // a validator's rule asks whether the effective IBrighterOptions descriptor is this one.
            // ServiceKey is part of the test because that is what TryAdd itself matches on - without
            // it, a host with a KEYED IBrighterOptions would get no Brighter registration at all.
            if (services.Any(d => d.ServiceType == typeof(IBrighterOptions) && d.ServiceKey is null))
                return;

            var descriptor = ServiceDescriptor.Singleton<IBrighterOptions>(sp =>
            {
                var options = optionsFunc(sp)
                    ?? throw new InvalidOperationException("The Brighter options factory returned null.");
                var over = sp.GetService<ScopeAffinityOverride>();
                if (over is not null)
                    options.DefaultScopeAffinity = over.Affinity; // D18: the extension wins
                return options;
            });

            services.Add(descriptor);
            services.AddSingleton(new BrighterOptionsRegistration(descriptor));
        }

        // By factory, and before the transforms are scanned, so a container with no key store still passes ValidateOnBuild
        // and the transformer takes Brighter's registry, which holds the key store pipeline, not one the host registered
        private static void RegisterEncryptPayloadTransformer(IServiceCollection services)
        {
            services.TryAddTransient(sp => new EncryptPayloadTransformer(
                sp.GetRequiredService<IAmAKeyStore>(),
                sp.GetRequiredService<IAmAKeyStoreAsync>(),
                sp.GetRequiredService<BrighterResiliencePipelineRegistry>().Registry));
        }

        private static void RegisterResiliencePipelineRegistry(IBrighterBuilder builder)
        {
            builder.Services.TryAddSingleton(sp => new BrighterResiliencePipelineRegistry(
                sp.GetRequiredService<IBrighterOptions>(), builder.ResiliencePolicyRegistry));
        }

        /// <summary>
        ///We use AddProducers to register an external bus, which is a bus that is not the Brighter In-Memory Bus.
        /// The external bus uses Message Oriented Middleware (MoM) to dispatch a message from a producer
        /// to a consumer. 
        /// Registers singletons with the service collection :-
        ///     -- An Outbox Producer Mediator - used to send message externally via an Outbox:
        ///     -- Producer Registry - A list of producers we can send middleware messages with 
        ///     -- Outbox - stores messages so that they can be written in the same transaction as entity writes
        ///     -- Outbox Transaction Provider - used to provide a transaction that spans the Outbox write and
        ///         your updates to your entities
        ///     -- RelationalDb Connection Provider - if your transaction provider is for a relational db we register this
        ///         interface to access your Db and make it available to your own classes
        ///     -- Transaction Connection Provider  - if your transaction provider is also a relational db connection
        ///         provider it will implement this interface which inherits from both
        ///     -- External Bus Configuration - the configuration parameters for an external bus, mainly used internally
        ///     -- UseRpc - do we want to use RPC i.e. a command blocks waiting for a response, over middleware.
        /// </summary>
        /// <param name="brighterBuilder">The Brighter builder to add this option to</param>
        /// <param name="configure">A callback that allows you to configure <see cref="ProducersConfiguration"/> options</param>
        /// <param name="serviceLifetime">The DI container registration lifetime for the transaction provider (default: Transient)</param>
        /// <returns>The Brighter builder to allow chaining of requests</returns>
        /// <remarks>
        /// A <see cref="RelationDatabaseOutbox"/> supplies its configuration as a singleton
        /// <see cref="IAmARelationalDatabaseConfiguration"/> when that service is not already registered.
        /// Existing explicit registrations retain their lifetimes. A later ordinary service registration
        /// overrides this fallback for single-service resolution; a later <c>TryAdd</c> does not.
        /// </remarks>
        public static IBrighterBuilder AddProducers(
            this IBrighterBuilder brighterBuilder,
            Action<ProducersConfiguration> configure,
            ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
        {
            if (brighterBuilder is null)
                throw new ArgumentNullException($"{nameof(brighterBuilder)} cannot be null.", nameof(brighterBuilder));

            var busConfiguration = new ProducersConfiguration();
            configure?.Invoke(busConfiguration);

            if (busConfiguration.ProducerRegistry == null)
                throw new ConfigurationException("An external bus must have an IAmAProducerRegistry");

            if (busConfiguration.UseRpc && busConfiguration.ReplyQueueSubscriptions == null)
                throw new ConfigurationException("If the you configure RPC, you must configure the ReplyQueueSubscriptions");
            
            brighterBuilder.Services.TryAddSingleton<IAmAPublicationFinder, FindPublicationByPublicationTopicOrRequestType>();
            brighterBuilder.Services.TryAddSingleton(busConfiguration.ProducerRegistry);

            //default to using System Transactions if nothing provided, so we always technically can share the outbox transaction
            Type transactionProvider = busConfiguration.TransactionProvider ?? typeof(InMemoryTransactionProvider);

            //Find the transaction type from the provider
            Type transactionProviderInterface = typeof(IAmABoxTransactionProvider<>);
            Type? transactionType = null;
            foreach (Type i in transactionProvider.GetInterfaces())
            {
                if (i.IsGenericType && i.GetGenericTypeDefinition() == transactionProviderInterface)
                {
                    transactionType = i.GetGenericArguments()[0];
                }
            }

            if (transactionType == null)
                throw new ConfigurationException(
                    $"Unable to register provider of type {transactionProvider.Name}. It does not implement {typeof(IAmABoxTransactionProvider<>).Name}.");

            //register the generic interface with the transaction type
            var boxProviderType = transactionProviderInterface.MakeGenericType(transactionType);

            // Register the transaction provider against both the generic and non-generic interface. The non-generic interface is needed by the CommandProcessor
            brighterBuilder.Services.Add(new ServiceDescriptor(boxProviderType, transactionProvider, serviceLifetime));
            brighterBuilder.Services.Add(new ServiceDescriptor(typeof(IAmABoxTransactionProvider), transactionProvider, serviceLifetime));

            if (busConfiguration.ConnectionProvider != null)
                RegisterConnectionAndTransactionProvider(brighterBuilder, busConfiguration.ConnectionProvider, transactionProvider, serviceLifetime);
            
            //we always need an outbox in case of producer callbacks
            var outbox = busConfiguration.Outbox ?? CreateDefaultOutbox(busConfiguration);

            //we create the outbox from interfaces from the determined transaction type to prevent the need
            //to pass generic types as we know the transaction provider type
            var syncOutboxType = typeof(IAmAnOutboxSync<,>).MakeGenericType(typeof(Message), transactionType);
            var asyncOutboxType = typeof(IAmAnOutboxAsync<,>).MakeGenericType(typeof(Message), transactionType);

            var outboxInterfaces = outbox.GetType().GetInterfaces();
            var hasSyncOutbox = outboxInterfaces
                .FirstOrDefault(i => i.IsGenericType && i == syncOutboxType) != null;
            var hasAsyncOutbox = outboxInterfaces
                .FirstOrDefault(i => i.IsGenericType && i == asyncOutboxType) != null;

            if (!hasSyncOutbox && !hasAsyncOutbox)
            {
                throw new ConfigurationException(
                    $"Unable to register outbox of type {outbox.GetType().Name} - no transaction provider has been registered that matches the outbox's transaction type");
            }

            if (outbox is RelationDatabaseOutbox relationalOutbox)
                brighterBuilder.Services.TryAddSingleton<IAmARelationalDatabaseConfiguration>(relationalOutbox.DatabaseConfiguration);

            brighterBuilder.Services.Add(new ServiceDescriptor(typeof(IAmAnOutbox), _ => outbox, ServiceLifetime.Singleton));

            if (hasSyncOutbox)
            {
                var outboxDescriptor =
                        new ServiceDescriptor(syncOutboxType, _ => outbox, ServiceLifetime.Singleton);
                brighterBuilder.Services.Add(outboxDescriptor);
            }

            if (hasAsyncOutbox)
            {
                var asyncOutboxdescriptor =
                        new ServiceDescriptor(asyncOutboxType, _ => outbox, ServiceLifetime.Singleton);
                brighterBuilder.Services.Add(asyncOutboxdescriptor);
            }

            //if the outbox supports causation tracking, register it under that role interface too (same instance)
            if (outbox is IAmACausationTrackingOutbox)
            {
                brighterBuilder.Services.Add(
                    new ServiceDescriptor(typeof(IAmACausationTrackingOutbox), _ => outbox, ServiceLifetime.Singleton));
            }

            // If no distributed locking service is added, then add the in memory variant
            var distributedLock = busConfiguration.DistributedLock ?? new InMemoryLock();
            brighterBuilder.Services.AddSingleton(distributedLock);

            if (busConfiguration.UseRpc)
                brighterBuilder.Services.TryAddSingleton<IUseRpc>(new UseRpc(busConfiguration.UseRpc, busConfiguration.ReplyQueueSubscriptions!));
            
            brighterBuilder.Services.TryAddSingleton<IAmProducersConfiguration>(busConfiguration);
            RegisterResiliencePipelineRegistry(brighterBuilder);
           
            brighterBuilder.Services.TryAdd(new ServiceDescriptor(typeof(IAmAnOutboxProducerMediator),
               (serviceProvider) => BuildOutBoxProducerMediator(
                   serviceProvider, transactionType, busConfiguration, outbox
               ) ?? throw new ConfigurationException("Unable to create an outbox producer mediator. Ensure IAmProducersConfiguration, IAmABoxTransactionProvider, and IAmAnOutbox are registered."),
               ServiceLifetime.Singleton));

            return brighterBuilder;
        }

        /// <summary>
        /// Registers an external bus with deferred configuration via IServiceProvider.
        /// We use AddProducers to register an external bus, which is a bus that is not the Brighter In-Memory Bus.
        /// The external bus uses Message Oriented Middleware (MoM) to dispatch a message from a producer
        /// to a consumer.
        /// Registers singletons with the service collection :-
        ///     -- An Outbox Producer Mediator - used to send message externally via an Outbox:
        ///     -- Producer Registry - A list of producers we can send middleware messages with
        ///     -- Outbox - stores messages so that they can be written in the same transaction as entity writes
        ///     -- Outbox Transaction Provider - used to provide a transaction that spans the Outbox write and
        ///         your updates to your entities
        ///     -- RelationalDb Connection Provider - if your transaction provider is for a relational db we register this
        ///         interface to access your Db and make it available to your own classes
        ///     -- Transaction Connection Provider  - if your transaction provider is also a relational db connection
        ///         provider it will implement this interface which inherits from both
        ///     -- External Bus Configuration - the configuration parameters for an external bus, mainly used internally
        ///     -- UseRpc - do we want to use RPC i.e. a command blocks waiting for a response, over middleware.
        /// </summary>
        /// <param name="brighterBuilder">The Brighter builder to add this option to</param>
        /// <param name="configure">A callback that receives IServiceProvider and returns configured ProducersConfiguration</param>
        /// <param name="serviceLifetime">The DI container registration lifetime for the transaction provider (default: Transient)</param>
        /// <returns>The Brighter builder to allow chaining of requests</returns>
        /// <remarks>
        /// Note: This overload enables access to the service provider during configuration,
        /// allowing resolution of other registered services when configuring producers.
        /// Register <see cref="IAmARelationalDatabaseConfiguration"/> explicitly when a provider requires it.
        /// This deferred overload does not infer database configuration from the outbox.
        /// </remarks>
        public static IBrighterBuilder AddProducers(
            this IBrighterBuilder brighterBuilder,
            Func<IServiceProvider, ProducersConfiguration> configure,
            ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
        {
            if (brighterBuilder is null)
                throw new ArgumentNullException($"{nameof(brighterBuilder)} cannot be null.", nameof(brighterBuilder));
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));

            // Register IAmProducersConfiguration with deferred resolution
            brighterBuilder.Services.TryAddSingleton<IAmProducersConfiguration>(sp =>
            {
                var busConfiguration = configure(sp);

                if (busConfiguration.ProducerRegistry == null)
                    throw new ConfigurationException("An external bus must have an IAmAProducerRegistry");

                if (busConfiguration.UseRpc && busConfiguration.ReplyQueueSubscriptions == null)
                    throw new ConfigurationException("If the you configure RPC, you must configure the ReplyQueueSubscriptions");

                return busConfiguration;
            });

            brighterBuilder.Services.TryAddSingleton<IAmAPublicationFinder, FindPublicationByPublicationTopicOrRequestType>();

            // Register producer registry with deferred resolution
            brighterBuilder.Services.TryAddSingleton<IAmAProducerRegistry>(sp =>
            {
                var config = sp.GetRequiredService<IAmProducersConfiguration>();
                return config.ProducerRegistry!;
            });

            // Register transaction provider with deferred resolution
            // Note: We only register the non-generic IAmABoxTransactionProvider interface
            // The generic IAmABoxTransactionProvider<T> interface is not registered with this overload
            // because we don't know the transaction type until runtime when the configuration is resolved
            brighterBuilder.Services.Add(new ServiceDescriptor(typeof(IAmABoxTransactionProvider), sp =>
            {
                var busConfiguration = sp.GetRequiredService<IAmProducersConfiguration>();
                Type transactionProvider = busConfiguration.TransactionProvider ?? typeof(InMemoryTransactionProvider);
                return ActivatorUtilities.CreateInstance(sp, transactionProvider);
            }, serviceLifetime));

            // Register outbox and other components with deferred resolution
            brighterBuilder.Services.Add(new ServiceDescriptor(typeof(IAmAnOutbox), sp =>
            {
                var busConfiguration = sp.GetRequiredService<IAmProducersConfiguration>();
                var transactionProvider = sp.GetService<IAmABoxTransactionProvider>();
                var transactionType = CommandProcessor.GetTransactionTypeFromTransactionProvider(transactionProvider);

                if (transactionType == null)
                    throw new ConfigurationException("Unable to determine transaction type from transaction provider");

                var outbox = busConfiguration.Outbox ?? CreateDefaultOutbox(busConfiguration);

                // Validate outbox interfaces
                var syncOutboxType = typeof(IAmAnOutboxSync<,>).MakeGenericType(typeof(Message), transactionType);
                var asyncOutboxType = typeof(IAmAnOutboxAsync<,>).MakeGenericType(typeof(Message), transactionType);

                var outboxInterfaces = outbox.GetType().GetInterfaces();
                var hasSyncOutbox = outboxInterfaces.FirstOrDefault(i => i.IsGenericType && i == syncOutboxType) != null;
                var hasAsyncOutbox = outboxInterfaces.FirstOrDefault(i => i.IsGenericType && i == asyncOutboxType) != null;

                if (!hasSyncOutbox && !hasAsyncOutbox)
                {
                    throw new ConfigurationException(
                        $"Unable to register outbox of type {outbox.GetType().Name} - no transaction provider has been registered that matches the outbox's transaction type");
                }

                return outbox;
            }, ServiceLifetime.Singleton));

            //Resolve the outbox under the causation-tracking role interface too (same instance). Unlike the
            //eager AddProducers overload — which knows the concrete outbox and can register this conditionally
            //(see above) — this overload defers outbox creation to a factory, so the outbox type is unknown at
            //registration time and we cannot omit the descriptor for a non-tracking outbox. The factory
            //therefore returns null when the outbox does not implement the role; the only consumer
            //(UseInboxHandler) takes it as an optional ctor arg resolved via GetService, so a null is expected.
            //Note: because the descriptor IS registered here, GetRequiredService<IAmACausationTrackingOutbox>()
            //returns null (rather than throwing) for a non-tracking outbox — use GetService and null-check.
            brighterBuilder.Services.Add(new ServiceDescriptor(typeof(IAmACausationTrackingOutbox),
                sp => (sp.GetRequiredService<IAmAnOutbox>() as IAmACausationTrackingOutbox)!,
                ServiceLifetime.Singleton));

            brighterBuilder.Services.AddSingleton<IDistributedLock>(sp =>
            {
                var busConfiguration = sp.GetRequiredService<IAmProducersConfiguration>();
                return busConfiguration.DistributedLock ?? new InMemoryLock();
            });

            brighterBuilder.Services.TryAddSingleton<IUseRpc>(sp =>
            {
                var busConfiguration = sp.GetRequiredService<IAmProducersConfiguration>();
                if (busConfiguration.UseRpc)
                    return new UseRpc(busConfiguration.UseRpc, busConfiguration.ReplyQueueSubscriptions!);
                return null!;
            });

            RegisterResiliencePipelineRegistry(brighterBuilder);

            brighterBuilder.Services.TryAdd(new ServiceDescriptor(typeof(IAmAnOutboxProducerMediator), sp =>
            {
                var busConfiguration = sp.GetRequiredService<IAmProducersConfiguration>();
                var transactionProvider = sp.GetService<IAmABoxTransactionProvider>();
                var transactionType = CommandProcessor.GetTransactionTypeFromTransactionProvider(transactionProvider);
                var outbox = sp.GetRequiredService<IAmAnOutbox>();

                if (transactionType == null)
                    throw new ConfigurationException("Unable to determine transaction type from transaction provider");

                return BuildOutBoxProducerMediator(
                    sp, transactionType, busConfiguration as ProducersConfiguration ?? new ProducersConfiguration
                    {
                        ProducerRegistry = busConfiguration.ProducerRegistry,
                        Outbox = outbox
                    }, outbox
                ) ?? throw new ConfigurationException("Unable to create an outbox producer mediator. Ensure IAmProducersConfiguration, IAmABoxTransactionProvider, and IAmAnOutbox are registered.");
            }, ServiceLifetime.Singleton));

            return brighterBuilder;
        }

        /// <summary>
        /// Set a default <see cref="IAmAPublicationFinder"/>
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="lifetime"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static IBrighterBuilder UsePublicationFinder<T>(this IBrighterBuilder builder, ServiceLifetime lifetime = ServiceLifetime.Transient)
            where T : class, IAmAPublicationFinder
        {
            builder.Services.Add(new ServiceDescriptor(typeof(IAmAPublicationFinder), typeof(T), lifetime));
            return builder;
        }
        
        /// <summary>
        /// Set a default <see cref="IAmAPublicationFinder"/>
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="instance"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static IBrighterBuilder UsePublicationFinder<T>(this IBrighterBuilder builder, T instance)
            where T : class, IAmAPublicationFinder
        {
            builder.Services.AddSingleton<IAmAPublicationFinder>(instance);
            return builder;
        }
        
         /// <summary>
         /// An external request scheduler factory
         /// </summary>
         /// <param name="builder">The builder.</param>
         /// <param name="factory">The message scheduler factory</param>
         /// <returns></returns>
         public static IBrighterBuilder UseScheduler<T>(this IBrighterBuilder builder, T factory)
            where T : IAmAMessageSchedulerFactory, IAmARequestSchedulerFactory
         { 
             builder
                 .UseRequestScheduler(factory)
                 .UseMessageScheduler(factory);
             return builder;
         }
         
         /// <summary>
         /// An external request scheduler factory
         /// </summary>
         /// <param name="builder">The builder.</param>
         /// <param name="factory">The message scheduler factory</param>
         /// <returns></returns>
         public static IBrighterBuilder UseScheduler<T>(this IBrighterBuilder builder, Func<IServiceProvider, T> factory)
            where T : IAmAMessageSchedulerFactory, IAmARequestSchedulerFactory
         {
             builder
                 .UseRequestScheduler(provider => factory(provider))
                 .UseMessageScheduler(provider => factory(provider));
             return builder;
         }
        
        /// <summary>
        /// An external request scheduler factory
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="factory">The message scheduler factory</param>
        /// <returns></returns>
        public static IBrighterBuilder UseRequestScheduler(this IBrighterBuilder builder, IAmARequestSchedulerFactory factory)
        {
            builder.Services.AddSingleton(factory);
            builder.Services.TryAddSingleton(provide =>
            {
                var command = provide.GetRequiredService<IAmACommandProcessor>();
                var schedulerfactory = provide.GetRequiredService<IAmARequestSchedulerFactory>();
                return schedulerfactory.CreateSync(command);
            });
            builder.Services.TryAddSingleton(provide =>
            {
                var command = provide.GetRequiredService<IAmACommandProcessor>();
                var schedulerFactory = provide.GetRequiredService<IAmARequestSchedulerFactory>();
                return schedulerFactory.CreateAsync(command);
            });
            return builder;
        }
        
        /// <summary>
        /// An external request scheduler factory
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="factory">The message scheduler factory</param>
        /// <returns></returns>
        public static IBrighterBuilder UseRequestScheduler(this IBrighterBuilder builder, Func<IServiceProvider, IAmARequestSchedulerFactory> factory)
        {
            builder.Services.AddSingleton(factory);
            return builder;
        }
        
        /// <summary>
        /// An external message scheduler factory
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="factory">The message scheduler factory</param>
        /// <returns></returns>
        public static IBrighterBuilder UseMessageScheduler(this IBrighterBuilder builder, IAmAMessageSchedulerFactory factory)
        {
            builder.Services.AddSingleton(factory);
            builder.Services.TryAddSingleton(provider =>
            {
                var messageSchedulerFactory = provider.GetRequiredService<IAmAMessageSchedulerFactory>();
                var processor = provider.GetRequiredService<IAmACommandProcessor>();
                return messageSchedulerFactory.Create(processor);
            });
            builder.Services.TryAddSingleton(provide => (IAmAMessageSchedulerAsync)provide.GetRequiredService<IAmAMessageScheduler>());
            builder.Services.TryAddSingleton(provide => (IAmAMessageSchedulerSync)provide.GetRequiredService<IAmAMessageScheduler>());
            return builder;
        }
        
        /// <summary>
        /// An external message scheduler factory
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="factory">The message scheduler factory</param>
        /// <returns></returns>
        public static IBrighterBuilder UseMessageScheduler(this IBrighterBuilder builder, Func<IServiceProvider, IAmAMessageSchedulerFactory> factory)
        {
            builder.Services.AddSingleton(factory);
            return builder;
        }
        
        private static INeedInstrumentation AddEventBus(
            IServiceProvider provider,
            INeedMessaging messagingBuilder,
            IUseRpc? useRequestResponse)
        {
            var eventBus = provider.GetService<IAmAnOutboxProducerMediator>();
            var hasEventBus = eventBus != null;
            
            var eventBusConfiguration = provider.GetService<IAmProducersConfiguration>();
            var serviceActivatorOptions = provider.GetService<IAmConsumerOptions>();

            //The transaction provider is often scoped, such as when we have a DbContext. We only need to pull
            //the transaction type, so we create a scope to get the provider, then pull the type from it
            Type? transactionType = null;
            using (IServiceScope serviceScope = provider.CreateScope())
            {
                var transactionProvider = serviceScope.ServiceProvider.GetService<IAmABoxTransactionProvider>();
                transactionType = CommandProcessor.GetTransactionTypeFromTransactionProvider(transactionProvider);
            }

            INeedInstrumentation? instrumentationBuilder = null;
            bool useRpc = useRequestResponse != null && useRequestResponse.RPC;

            if (!hasEventBus)
                instrumentationBuilder = messagingBuilder.NoExternalBus();

            if (hasEventBus && !useRpc)
            {
                instrumentationBuilder = messagingBuilder.ExternalBus(
                    ExternalBusType.FireAndForget,
                    eventBus!,
                    transactionType,
                    eventBusConfiguration!.ResponseChannelFactory,
                    eventBusConfiguration.ReplyQueueSubscriptions,
                    serviceActivatorOptions?.InboxConfiguration);
            }

            if (hasEventBus && useRpc)
            {
                instrumentationBuilder = messagingBuilder.ExternalBus(
                    ExternalBusType.RPC,
                    eventBus!,
                    transactionType,
                    eventBusConfiguration!.ResponseChannelFactory,
                    eventBusConfiguration.ReplyQueueSubscriptions,
                    serviceActivatorOptions?.InboxConfiguration);
            }

            return instrumentationBuilder!;
        }

        private static IPolicyRegistry<string>? AddDefaults(IPolicyRegistry<string>? policyRegistry)
        {
            if (policyRegistry == null)
                throw new ConfigurationException("You must add a policy registry, to which defaults can be added");
            
#pragma warning disable CS0618 // Type or member is obsolete
            if (!policyRegistry.ContainsKey(CommandProcessor.RETRYPOLICY))
                throw new ConfigurationException(
                    "The policy registry is missing the CommandProcessor.RETRYPOLICY policy which is required");

            if (!policyRegistry.ContainsKey(CommandProcessor.CIRCUITBREAKER))
                throw new ConfigurationException(
                    "The policy registry is missing the CommandProcessor.CIRCUITBREAKER policy which is required");
#pragma warning restore CS0618 // Type or member is obsolete

            return policyRegistry;
        }

        private static IAmACommandProcessor BuildCommandProcessor(IServiceProvider provider)
        {
            provider.GetRequiredService<ApplicationLogging.FactoryRegistration>();

            var options = provider.GetRequiredService<IBrighterOptions>();
            var subscriberRegistry = provider.GetRequiredService<ServiceCollectionSubscriberRegistry>();
            var useRequestResponse = provider.GetService<IUseRpc>();

            var handlerFactory = new ServiceProviderHandlerFactory(provider);
            var handlerConfiguration = new HandlerConfiguration(subscriberRegistry, handlerFactory);

            var handlerBuilder = CommandProcessorBuilder.StartNew(
                provider.GetService<IAmConsumerOptions>()?.InboxConfiguration);

            var featureSwitchRegistry = provider.GetService<IAmAFeatureSwitchRegistry>();

            if (featureSwitchRegistry != null)
                handlerBuilder = handlerBuilder.ConfigureFeatureSwitches(featureSwitchRegistry);
            
            var pollyBuilder = handlerBuilder.Handlers(handlerConfiguration);

            var resiliencePipelineRegistry = provider.GetRequiredService<BrighterResiliencePipelineRegistry>().Registry;
#pragma warning disable CS0618 // Type or member is obsolete
            var messagingBuilder = pollyBuilder.Resilience(resiliencePipelineRegistry, options.PolicyRegistry);
#pragma warning restore CS0618 // Type or member is obsolete

            
            var command = AddEventBus(provider, messagingBuilder, useRequestResponse)
                .ConfigureInstrumentation(provider.GetService<IAmABrighterTracer>(), options.InstrumentationOptions)
                .RequestContextFactory(provider.GetRequiredService<IAmARequestContextFactory>())
                .RequestSchedulerFactory(provider.GetRequiredService<IAmARequestSchedulerFactory>())
                .Build();
            
            var eventBusConfiguration = provider.GetService<IAmProducersConfiguration>();
            var producerRegistry = provider.GetService<IAmAProducerRegistry>();
            var messageSchedulerFactory = eventBusConfiguration?.MessageSchedulerFactory ?? provider.GetRequiredService<IAmAMessageSchedulerFactory>();
            producerRegistry?.Producers
                .Each(x => x.Scheduler ??= messageSchedulerFactory.Create(command));

            return command;
        }
        
        private static IAmAnOutboxProducerMediator? BuildOutBoxProducerMediator(
            IServiceProvider serviceProvider,
            Type transactionType,
            ProducersConfiguration busConfiguration,
            IAmAnOutbox outbox) 
        {
            var resiliencePipelineRegistry = serviceProvider.GetRequiredService<BrighterResiliencePipelineRegistry>().Registry;
            //Because the bus has specialized types as members, we need to create the bus type dynamically
            //again to prevent someone configuring Brighter from having to pass generic types
            var busType = typeof(OutboxProducerMediator<,>).MakeGenericType(typeof(Message), transactionType);

            //the registry and transform factories are newed up here solely for this mediator and are not
            //container-registered, so the mediator is their sole owner and disposes them at container teardown
            //(the trailing ownsRegistry/ownsTransformerFactories arguments). Activator.CreateInstance does not
            //apply constructor default values, so these positional arguments must be supplied explicitly.
            var mediator = (IAmAnOutboxProducerMediator?)Activator.CreateInstance(
                busType,
                busConfiguration.ProducerRegistry,
                resiliencePipelineRegistry,
                MessageMapperRegistry(serviceProvider),
                TransformFactory(serviceProvider),
                TransformFactoryAsync(serviceProvider),
                Tracer(serviceProvider),
                PublicationFinder(serviceProvider),
                outbox,
                OutboxCircuitBreaker(serviceProvider),
                RequestContextFactory(serviceProvider),
                busConfiguration.OutboxTimeout,
                busConfiguration.MaxOutStandingMessages,
                busConfiguration.MaxOutStandingCheckInterval,
                busConfiguration.OutBoxBag,
                TimeProvider.System,
                busConfiguration.InstrumentationOptions,
                true,
                true,
                OutboxMeter(serviceProvider),
                OutboxNotifications(serviceProvider));

            WarnOfMaxAgesWithoutArchiver(serviceProvider, transactionType, busConfiguration.ProducerRegistry);

            return mediator;
        }

        private static void WarnOfMaxAgesWithoutArchiver(
            IServiceProvider serviceProvider,
            Type transactionType,
            IAmAProducerRegistry? producerRegistry)
        {
            var loggerFactory = serviceProvider.GetService<ILoggerFactory>();
            if (loggerFactory is null || producerRegistry is null || IsArchiverRegistered(serviceProvider, transactionType))
                return;

            var logger = loggerFactory.CreateLogger(typeof(ServiceCollectionExtensions));
            var maxAges = OutboxMaxAges.From(producerRegistry.Producers.Select(producer => producer.Publication));
            foreach (var maxAge in maxAges.ByTopic)
            {
                logger.LogWarning(
                    "Topic {Topic} has a max age of {MaxAge}, but no outbox archiver is registered in this container: unless an archiver runs elsewhere, its expired messages stay in the outbox",
                    maxAge.Key,
                    maxAge.Value);
            }
        }

        private static bool IsArchiverRegistered(IServiceProvider serviceProvider, Type transactionType)
        {
            var archiverType = typeof(OutboxArchiver<,>).MakeGenericType(typeof(Message), transactionType);
            return serviceProvider.GetService<IServiceProviderIsService>()?.IsService(archiverType) == true;
        }

        /// <summary>
        /// Configures a copy of Brighter's process-wide JSON serialization options.
        /// </summary>
        /// <param name="brighterBuilder">The builder to continue configuring.</param>
        /// <param name="configure">The action to apply to a mutable copy of the current options.</param>
        /// <returns>The same builder for further configuration.</returns>
        /// <remarks>
        /// Existing settings and converters are preserved, even if the current options have already been used in serialization.
        /// The copy replaces <see cref="JsonSerialisationOptions.Options"/> only after <paramref name="configure"/> succeeds.
        /// Callers retaining an earlier options instance continue to use that instance and its settings.
        /// </remarks>
        public static IBrighterBuilder ConfigureJsonSerialisation(this IBrighterBuilder brighterBuilder,
            Action<JsonSerializerOptions> configure)
        {
            var options = new JsonSerializerOptions(JsonSerialisationOptions.Options);
            configure.Invoke(options);
            JsonSerialisationOptions.Options = options;

            return brighterBuilder;
        }

        /// <summary>
        /// Registers message mappers with the registry. Normally you don't need to call this, it is called by the builder for Brighter or the Service Activator
        /// Visibility is required for use from both
        /// </summary>
        /// <param name="provider">The IoC container to request the message mapper registry from</param>
        /// <returns>The message mapper registry, populated with any message mappers from the ioC container</returns>
        public static MessageMapperRegistry MessageMapperRegistry(IServiceProvider provider)
        {
            var serviceCollectionMessageMapperRegistry = provider.GetRequiredService<ServiceCollectionMessageMapperRegistryBuilder>();

            var messageMapperRegistry = new MessageMapperRegistry(
                new ServiceProviderMapperFactory(provider),
                new ServiceProviderMapperFactoryAsync(provider),
                serviceCollectionMessageMapperRegistry.DefaultMessageMapper,
                serviceCollectionMessageMapperRegistry.DefaultMessageMapperAsync
            );

            foreach (var messageMapper in serviceCollectionMessageMapperRegistry.Mappers)
            {
                messageMapperRegistry.Register(messageMapper.Key, messageMapper.Value);
            }

            foreach (var messageMapper in serviceCollectionMessageMapperRegistry.AsyncMappers)
            {
                messageMapperRegistry.RegisterAsync(messageMapper.Key, messageMapper.Value);
            }
            

            return messageMapperRegistry;
        }

        private static void RegisterConnectionAndTransactionProvider(IBrighterBuilder brighterBuilder, 
            Type connectionProvider,
            Type transactionProvider,
            ServiceLifetime serviceLifetime)
        {
            var connectionProviderInterface = GetConnectionProviderInterface(connectionProvider);
            if (connectionProviderInterface != null)
            {
                brighterBuilder.Services.TryAdd(new ServiceDescriptor(connectionProviderInterface, connectionProvider, serviceLifetime));
                
                var transactionProviderInterface = GetTransactionInterface(transactionProvider, connectionProviderInterface);
                if (transactionProviderInterface != null)
                {
                    brighterBuilder.Services.TryAdd(new ServiceDescriptor(transactionProviderInterface, transactionProvider, serviceLifetime));
                }
            }
            return;

            static Type? GetConnectionProviderInterface(Type type)
            {
                // all connection provider interfaces must be extended from IAmAConnectionProvider  
                var interfaces = GetInterfaces(type);
                foreach (var @interface in interfaces)
                {
                    if (typeof(IAmAConnectionProvider).IsAssignableFrom(@interface) 
                        && !typeof(IAmABoxTransactionProvider).IsAssignableFrom(@interface)) 
                    {
                        return @interface;
                    }
                }
                
                return null;
            }
            
            static Type? GetTransactionInterface(Type type, Type connectionProvider)
            {
                // All Brighter transaction provider interface must be extended from connection provider and IAmABoxTransactionProvider
                var interfaces = GetInterfaces(type);
                foreach (var @interface in interfaces)
                {
                    if (connectionProvider.IsAssignableFrom(@interface) 
                        && typeof(IAmABoxTransactionProvider).IsAssignableFrom(@interface)) 
                    {
                        return @interface;
                    }
                }
                
                return null;
            }
            
            static IEnumerable<Type> GetInterfaces(Type type)
            {
                var interfaces = type.GetInterfaces().AsEnumerable();

                if (type.BaseType != null)
                {
                    interfaces = interfaces.Concat(GetInterfaces(type.BaseType));
                }

                return interfaces;
            }
        }

        /// <summary>
        /// Grabs the Request Context Factory from DI. Mainly used to create a similar level of
        /// abstraction to the other providers for building an external service bus
        /// </summary>
        /// <param name="provider"></param>
        public static IAmARequestContextFactory RequestContextFactory(IServiceProvider provider)
        {
            return provider.GetRequiredService<IAmARequestContextFactory>();
        }

        public static IAmAPublicationFinder PublicationFinder(IServiceProvider provider)
        {
            return provider.GetRequiredService<IAmAPublicationFinder>();
        }
        
        /// <summary>
        /// Creates the default <see cref="InMemoryOutbox"/> when no explicit outbox is provided.
        /// Uses <see cref="IAmProducersConfiguration.DefaultBoxConfiguration"/> when set;
        /// otherwise built-in defaults are used.
        /// </summary>
        private static InMemoryOutbox CreateDefaultOutbox(IAmProducersConfiguration busConfiguration)
        {
            var boxConfig = busConfiguration.DefaultBoxConfiguration;
            var outbox = new InMemoryOutbox(TimeProvider.System);

            if (boxConfig != null)
            {
                outbox.EntryLimit = boxConfig.EntryLimit;
                outbox.EntryTimeToLive = boxConfig.EntryTimeToLive;
                outbox.ExpirationScanInterval = boxConfig.ExpirationScanInterval;
                outbox.CompactionPercentage = boxConfig.CompactionPercentage;
            }

            return outbox;
        }

        private static IAmABrighterTracer? Tracer(IServiceProvider serviceProvider)
        {
            return serviceProvider.GetService<IAmABrighterTracer>();
        }
        
        private static IAmAnOutboxCircuitBreaker? OutboxCircuitBreaker(IServiceProvider serviceProvider)
        {
            return serviceProvider.GetService<IAmAnOutboxCircuitBreaker>();
        }

        private static IAmABrighterOutboxMeter? OutboxMeter(IServiceProvider serviceProvider)
        {
            return serviceProvider.GetService<IAmABrighterOutboxMeter>();
        }

        /// <summary>                                                            x
        /// Creates transforms. Normally you don't need to call this, it is called by the builder for Brighter or
        /// the Service Activator
        /// Visibility is required for use from both
        /// </summary>
        /// <param name="provider">The IoC container to build the transform factory over</param>
        /// <returns></returns>
        public static ServiceProviderTransformerFactory TransformFactory(IServiceProvider provider)
        {
            return new ServiceProviderTransformerFactory(provider);
        }

        /// <summary>
        /// Creates transforms. Normally you don't need to call this, it is called by the builder for Brighter or
        /// the Service Activator
        /// Visibility is required for use from both
        /// </summary>
        /// <param name="provider">The IoC container to build the transform factory over</param>
        /// <returns></returns>
        public static ServiceProviderTransformerFactoryAsync TransformFactoryAsync(IServiceProvider provider)
        {
            return new ServiceProviderTransformerFactoryAsync(provider);
        }

        /// <summary>
        /// Turns on outbox notifications: registers an <see cref="IAmAnOutboxNotificationRegistry"/> with one channel
        /// for each publication of the producer registry. The outbox producer mediator raises notifications on it, and
        /// so does the outbox archiver that <c>UseOutboxArchiver</c> adds.
        /// </summary>
        /// <param name="brighterBuilder">The Brighter builder to add notifications to</param>
        /// <param name="configure">
        /// An optional action that sets the <see cref="OutboxNotificationOptions"/>; when null, the defaults apply
        /// </param>
        /// <returns>The Brighter builder to allow chaining of requests</returns>
        /// <remarks>
        /// The registry is built over the <see cref="IAmAProducerRegistry"/> that <c>AddProducers</c> registers, so use
        /// this with <c>AddProducers</c>; without it, resolving the registry fails. Each container built from the
        /// service collection gets its own registry. When called more than once, the options of the first call are
        /// kept.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="brighterBuilder"/> is null</exception>
        /// <exception cref="ConfigurationException">Thrown when the options are invalid; nothing is registered</exception>
        public static IBrighterBuilder UseOutboxNotifications(
            this IBrighterBuilder brighterBuilder,
            Action<OutboxNotificationOptions>? configure = null)
        {
            if (brighterBuilder is null)
                throw new ArgumentNullException(nameof(brighterBuilder));

            var options = new OutboxNotificationOptions();
            configure?.Invoke(options);
            options.Validate();

            brighterBuilder.Services.TryAddSingleton<IAmAnOutboxNotificationRegistry>(provider =>
                new OutboxNotificationRegistry(provider.GetRequiredService<IAmAProducerRegistry>(), options));

            return brighterBuilder;
        }

        /// <summary>
        /// Gets the outbox notification registry, which <see cref="UseOutboxNotifications"/> registers.
        /// </summary>
        /// <param name="provider">The IoC container to request the registry from</param>
        /// <returns>The registry, or null when outbox notifications are not turned on</returns>
        /// <remarks>
        /// Normally you don't need to call this. The container builds the outbox producer mediator with it, and
        /// <c>UseOutboxArchiver</c> calls it, so both use the container's one registry. To read notifications, resolve
        /// <see cref="IAmAnOutboxNotificationRegistry"/> instead.
        /// </remarks>
        /// <exception cref="ConfigurationException">
        /// Thrown when another implementation of <see cref="IAmAnOutboxNotificationRegistry"/> is registered
        /// </exception>
        public static OutboxNotificationRegistry? OutboxNotifications(IServiceProvider provider)
        {
            var registry = provider.GetService<IAmAnOutboxNotificationRegistry>();
            return registry switch
            {
                null => null,
                OutboxNotificationRegistry notifications => notifications,
                _ => throw new ConfigurationException(
                    $"Outbox notifications need {nameof(OutboxNotificationRegistry)}, but {registry.GetType().FullName} is registered as {nameof(IAmAnOutboxNotificationRegistry)}.")
            };
        }
        
        /// <summary>
        /// Adds a singleton instance of an external luggage (claim check) store provider to the Brighter framework.
        /// This method is used when you have a pre-initialized instance of your storage provider.
        /// The store provider must implement both <see cref="IAmAStorageProvider"/> for synchronous operations
        /// and <see cref="IAmAStorageProviderAsync"/> for asynchronous operations.
        /// </summary>
        /// <typeparam name="TStoreProvider">The concrete type of the storage provider.
        /// Must implement <see cref="IAmAStorageProvider"/> and <see cref="IAmAStorageProviderAsync"/>.</typeparam>
        /// <param name="builder">The <see cref="IBrighterBuilder"/> instance to which the storage provider will be added.</param>
        /// <returns>The <see cref="IBrighterBuilder"/> instance for chaining.</returns>
        public static IBrighterBuilder UseExternalLuggageStore<TStoreProvider>(this IBrighterBuilder builder)
            where TStoreProvider : class, IAmAStorageProvider, IAmAStorageProviderAsync
        {
            builder.Services.AddSingleton<TStoreProvider>()
                .RegisterLuggageStore<TStoreProvider>();

            return builder;
        }
        
        /// <summary>
        /// Adds a singleton instance of an external luggage (claim check) store provider to the Brighter framework.
        /// This method is used when you have a pre-initialized instance of your storage provider.
        /// The store provider must implement both <see cref="IAmAStorageProvider"/> for synchronous operations
        /// and <see cref="IAmAStorageProviderAsync"/> for asynchronous operations.
        /// </summary>
        /// <typeparam name="TStoreProvider">The concrete type of the storage provider.
        /// Must implement <see cref="IAmAStorageProvider"/> and <see cref="IAmAStorageProviderAsync"/>.</typeparam>
        /// <param name="builder">The <see cref="IBrighterBuilder"/> instance to which the storage provider will be added.</param>
        /// <param name="storeProvider">The pre-initialized instance of the storage provider.</param>
        /// <returns>The <see cref="IBrighterBuilder"/> instance for chaining.</returns>
        public static IBrighterBuilder UseExternalLuggageStore<TStoreProvider>(this IBrighterBuilder builder, TStoreProvider storeProvider)
            where TStoreProvider : class, IAmAStorageProvider, IAmAStorageProviderAsync
        {
            builder.Services.AddSingleton(storeProvider)
                 .RegisterLuggageStore<TStoreProvider>();

            return builder;
        }
        
        /// <summary>
        /// Adds a singleton instance of a luggage (claim check) store provider to the Brighter framework,
        /// resolved via a factory function. This method is used when the storage provider
        /// needs to be instantiated by the service provider (e.g., to inject its own dependencies).
        /// The store provider must implement both <see cref="IAmAStorageProvider"/> for synchronous operations
        /// and <see cref="IAmAStorageProviderAsync"/> for asynchronous operations.
        /// </summary>
        /// <typeparam name="TStoreProvider">The concrete type of the storage provider.
        /// Must implement <see cref="IAmAStorageProvider"/> and <see cref="IAmAStorageProviderAsync"/>.</typeparam>
        /// <param name="builder">The <see cref="IBrighterBuilder"/> instance to which the storage provider will be added.</param>
        /// <param name="storeProvider">A factory function that takes an <see cref="IServiceProvider"/> and returns an instance of the storage provider.</param>
        /// <returns>The <see cref="IBrighterBuilder"/> instance for chaining.</returns>
        public static IBrighterBuilder UseExternalLuggageStore<TStoreProvider>(this IBrighterBuilder builder, Func<IServiceProvider, TStoreProvider> storeProvider)
            where TStoreProvider : class, IAmAStorageProvider, IAmAStorageProviderAsync
        {
            builder.Services.AddSingleton(storeProvider)
                .RegisterLuggageStore<TStoreProvider>();
            
            return builder;
        }

        private static void RegisterLuggageStore<TStoreProvider>(this IServiceCollection services)
            where TStoreProvider : class, IAmAStorageProvider, IAmAStorageProviderAsync
        {
            services
                .AddSingleton(provider =>
                {
                    IAmAStorageProvider store = provider.GetRequiredService<TStoreProvider>();
                    store.Tracer = provider.GetService<IAmABrighterTracer>();
                    store.EnsureStoreExists();
                    return store;
                })
                .AddSingleton(provider =>
                {
                    IAmAStorageProviderAsync store = provider.GetRequiredService<TStoreProvider>();
                    store.Tracer = provider.GetService<IAmABrighterTracer>();
                    store.EnsureStoreExistsAsync().GetAwaiter().GetResult();
                    return store;
                });
        }
    }
}
