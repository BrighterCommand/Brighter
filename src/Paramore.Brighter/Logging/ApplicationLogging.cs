using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Paramore.Brighter.Logging
{
    /// <summary>
    /// Provides loggers that follow the application's current logging factory.
    /// </summary>
    public static class ApplicationLogging
    {
        private static readonly LinkedList<ILoggerFactory> s_hostFactories = new();
        private static ILoggerFactory s_defaultFactory = new LoggerFactory();
        private static ILoggerFactory s_loggerFactory = s_defaultFactory;

        /// <summary>
        /// Gets or sets the factory used by both new and existing Brighter loggers.
        /// </summary>
        /// <value>The process-wide application logging factory.</value>
        /// <remarks>
        /// The caller owns the factory's lifetime. Replacing it does not dispose the previous factory
        /// or transfer scopes that were opened through that factory. Setting this property supersedes
        /// existing host registrations and supplies the fallback for subsequent hosts.
        /// </remarks>
        public static ILoggerFactory LoggerFactory
        {
            get => Volatile.Read(ref s_loggerFactory);
            set
            {
                lock (s_hostFactories)
                {
                    s_hostFactories.Clear();
                    s_defaultFactory = value;
                    Volatile.Write(ref s_loggerFactory, value);
                }
            }
        }

        /// <summary>
        /// Selects a host's logging factory for the lifetime of its service provider.
        /// </summary>
        /// <remarks>
        /// Brighter's dependency injection extensions share one registration per provider.
        /// The provider retains ownership of its factory.
        /// </remarks>
        public sealed class FactoryRegistration : IDisposable
        {
            private readonly LinkedListNode<ILoggerFactory>? _node;

            /// <summary>
            /// Registers the host factory if the host provides logging.
            /// </summary>
            /// <param name="factory">The host's factory, or null to leave logging unchanged.</param>
            public FactoryRegistration(ILoggerFactory? factory = null)
            {
                if (factory == null)
                    return;

                lock (s_hostFactories)
                {
                    _node = s_hostFactories.AddLast(factory);
                    Volatile.Write(ref s_loggerFactory, factory);
                }
            }

            /// <summary>
            /// Removes this registration, restoring the most recent remaining factory or the default.
            /// </summary>
            public void Dispose()
            {
                lock (s_hostFactories)
                {
                    if (_node?.List == null)
                        return;

                    s_hostFactories.Remove(_node);
                    Volatile.Write(ref s_loggerFactory, s_hostFactories.Last?.Value ?? s_defaultFactory);
                }
            }
        }

        /// <summary>
        /// Creates a logger for <typeparamref name="T"/> that follows changes to <see cref="LoggerFactory"/>.
        /// </summary>
        /// <typeparam name="T">The type used for the logging category.</typeparam>
        /// <returns>A logger that delegates to the current factory.</returns>
        public static ILogger CreateLogger<T>() => new ForwardingLogger<T>();

        /// <summary>
        /// Creates a logger for <paramref name="type"/> that follows changes to <see cref="LoggerFactory"/>.
        /// </summary>
        /// <param name="type">The type used for the logging category, including static types.</param>
        /// <returns>A logger that delegates to the current factory.</returns>
        public static ILogger CreateLogger(Type type) => new ForwardingLogger(factory => factory.CreateLogger(type));

        private sealed class ForwardingLogger<T>() : ForwardingLogger(factory => factory.CreateLogger<T>()), ILogger<T>;

        private class ForwardingLogger(Func<ILoggerFactory, ILogger> createLogger) : ILogger
        {
            private readonly object _sync = new();
            private LoggerBinding? _binding;

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull =>
                CurrentLogger.BeginScope(state);

            public bool IsEnabled(LogLevel logLevel) => CurrentLogger.IsEnabled(logLevel);

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                CurrentLogger.Log(logLevel, eventId, state, exception, formatter);

            private ILogger CurrentLogger
            {
                get
                {
                    var binding = Volatile.Read(ref _binding);
                    return binding != null && ReferenceEquals(binding.Factory, LoggerFactory)
                        ? binding.Logger
                        : RefreshLogger();
                }
            }

            private ILogger RefreshLogger()
            {
                lock (_sync)
                {
                    while (true)
                    {
                        var factory = LoggerFactory;
                        var binding = _binding;
                        if (binding != null && ReferenceEquals(binding.Factory, factory))
                            return binding.Logger;

                        try
                        {
                            binding = new LoggerBinding(factory, createLogger(factory));
                        }
                        catch (ObjectDisposedException) when (!ReferenceEquals(factory, LoggerFactory))
                        {
                            continue;
                        }

                        Volatile.Write(ref _binding, binding);
                        return binding.Logger;
                    }
                }
            }

            private sealed class LoggerBinding(ILoggerFactory factory, ILogger logger)
            {
                public ILoggerFactory Factory { get; } = factory;
                public ILogger Logger { get; } = logger;
            }
        }
    }
}
