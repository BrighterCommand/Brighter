#region Licence
/* The MIT License (MIT)
Copyright © 2024 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Outbox.Hosting
{
    public static class HostedServiceCollectionExtensions
    {
        /// <summary>
        /// Use a timer based outbox sweeper as a Hosted Service.
        /// </summary>
        /// <remarks>
        /// Also registers the <see cref="OutboxSweeperState"/> the sweeper writes to, on the container's <see cref="TimeProvider"/>
        /// (or <see cref="TimeProvider.System"/> when none is registered), so gauges and health checks can read it.
        /// </remarks>
        /// <param name="brighterBuilder">The Brighter Builder</param>
        /// <param name="timedOutboxSweeperOptionsAction">Configuration actions for the Timed outbox Sweeper <see cref="TimedOutboxSweeper"/></param>
        /// <returns>The Brighter Builder</returns>
        public static IBrighterBuilder UseOutboxSweeper(this IBrighterBuilder brighterBuilder,
            Action<TimedOutboxSweeperOptions>? timedOutboxSweeperOptionsAction = null)
        {
            var options = new TimedOutboxSweeperOptions();
            timedOutboxSweeperOptionsAction?.Invoke(options);
            
            brighterBuilder.Services.TryAddSingleton(options);
            brighterBuilder.Services.TryAddSingleton(sp =>
                new OutboxSweeperState(sp.GetService<TimeProvider>() ?? TimeProvider.System));
            brighterBuilder.Services.AddHostedService<TimedOutboxSweeper>();
            return brighterBuilder;
        }

        /// <summary>
        /// Use a timer based outbox archiver as a Hosted Service.
        /// </summary>
        /// <remarks>
        /// The archiver reads each topic's <see cref="Publication.MaxAge"/> from the container's
        /// <see cref="IAmAProducerRegistry"/>. Besides the dispatched messages, each run moves the messages that were
        /// never dispatched and are older than their topic's max age, and raises
        /// <see cref="OutboxNotificationKind.Expired"/> for them on the registry that <c>UseOutboxNotifications</c>
        /// registers, if you call it. Use the outbox's own transaction type as <typeparamref name="TTransaction"/>:
        /// with another type, the archiver finds no outbox to read, and the warning about a max age with no archiver
        /// does not see it.
        /// </remarks>
        /// <typeparam name="TTransaction">The transaction type of the outbox</typeparam>
        /// <param name="brighterBuilder">The Brighter Builder</param>
        /// <param name="archiveProvider">The archive provider that receives the archived messages</param>
        /// <param name="timedOutboxArchiverOptionsAction">Configuration actions for the Timed outbox Archiver <see cref="TimedOutboxArchiver{TMessage,TTransaction}"/></param>
        /// <returns>The Brighter Builder</returns>
        public static IBrighterBuilder UseOutboxArchiver<TTransaction>(this IBrighterBuilder brighterBuilder,
            IAmAnArchiveProvider archiveProvider,
            Action<TimedOutboxArchiverOptions>? timedOutboxArchiverOptionsAction = null)
        {
            var options = new TimedOutboxArchiverOptions();
            timedOutboxArchiverOptionsAction?.Invoke(options);
            brighterBuilder.Services.AddSingleton(archiveProvider);
            brighterBuilder.Services.TryAddSingleton(options);
            brighterBuilder.Services.TryAddSingleton(provider => new OutboxArchiver<Message, TTransaction>(
                provider.GetRequiredService<IAmAnOutbox>(),
                provider.GetRequiredService<IAmAnArchiveProvider>(),
                provider.GetService<IAmARequestContextFactory>(),
                options.ArchiveBatchSize,
                provider.GetService<IAmABrighterTracer>(),
                options.Instrumentation,
                provider.GetService<IAmAProducerRegistry>(),
                ServiceCollectionExtensions.OutboxNotifications(provider),
                TimeProvider.System));
            
            brighterBuilder.Services.AddHostedService<TimedOutboxArchiver<Message, TTransaction>>();

            return brighterBuilder;
        }

        /// <summary>
        /// Use the outbox stale-message monitor, which counts the messages in the outbox that have not been dispatched
        /// and are older than the stale age.
        /// </summary>
        /// <remarks>
        /// The settings are validated before anything is registered. When the monitor is added more than once, the
        /// settings of the first call are kept.
        /// </remarks>
        /// <param name="brighterBuilder">The Brighter Builder</param>
        /// <param name="staleMessageAge">How old a message that has not been dispatched must be to count as stale.</param>
        /// <param name="configure">Configuration actions for the other settings of the monitor <see cref="TimedOutboxStaleMessageMonitorOptions"/></param>
        /// <returns>The Brighter Builder</returns>
        /// <exception cref="ArgumentNullException"><paramref name="brighterBuilder"/> is null.</exception>
        /// <exception cref="ConfigurationException">A setting is outside the range the monitor accepts.</exception>
        public static IBrighterBuilder UseOutboxStaleMessageMonitor(this IBrighterBuilder brighterBuilder,
            TimeSpan staleMessageAge,
            Action<TimedOutboxStaleMessageMonitorOptions>? configure = null)
        {
            if (brighterBuilder is null)
                throw new ArgumentNullException(nameof(brighterBuilder));

            var options = new TimedOutboxStaleMessageMonitorOptions(staleMessageAge);
            configure?.Invoke(options);
            options.Validate();

            brighterBuilder.Services.TryAddSingleton(options);
            brighterBuilder.Services.TryAddSingleton<OutboxStaleMessageReadings>();
            brighterBuilder.Services.AddHostedService<TimedOutboxStaleMessageMonitor>();
            return brighterBuilder;
        }
    }
}
