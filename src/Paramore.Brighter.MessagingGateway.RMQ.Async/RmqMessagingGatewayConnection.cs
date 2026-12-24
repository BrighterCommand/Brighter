#region Licence

/* The MIT License (MIT)
Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography.X509Certificates;
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async
{
    public class RmqMessagingGatewayConnection : IAmGatewayConfiguration 
    {
        /// <summary>
      /// Sets Unique name for the subscription
      /// </summary>
      public string Name { get; set; } = Environment.MachineName;

      /// <summary>
      /// Gets or sets the ampq URI.
      /// </summary>
      /// <value>The ampq URI.</value>
      public AmqpUriSpecification? AmpqUri { get; set; }

        /// <summary>
        /// Gets or sets the exchange.
        /// </summary>
        /// <value>The exchange.</value>
        public Exchange? Exchange { get; set; }

        /// <summary>Name prefix shared by applications using the same native waiting queues in this virtual host.</summary>
        public string RequeueTopologyPrefix { get; set; } = RmqRetry.DEFAULT_PREFIX;

        /// <summary>Selects the scheduler for retries to a physical queue on this connection.</summary>
        public RequeueSchedulerMode RequeueScheduler { get; set; } = RequeueSchedulerMode.Native;

        /// <summary>
        /// Store native retries in the application's outbox before publishing. Register a producer for
        /// <paramref name="producerTopic"/> on the same RabbitMQ virtual host for sweeper replay.
        /// </summary>
        /// <typeparam name="TTransaction">The transaction type used by the outbox.</typeparam>
        /// <param name="outbox">The application's outbox. A duplicate insert must preserve the existing message.</param>
        /// <param name="producerTopic">The registered topic of the RabbitMQ replay producer.</param>
        /// <exception cref="ArgumentNullException">The outbox is null.</exception>
        /// <exception cref="ArgumentException">The replay topic is empty.</exception>
        public void UseRequeueOutbox<TTransaction>(IAmAnOutboxAsync<Message, TTransaction> outbox, RoutingKey producerTopic)
        {
            if (outbox == null)
                throw new ArgumentNullException(nameof(outbox));
            if (RoutingKey.IsNullOrEmpty(producerTopic))
                throw new ArgumentException("A replay producer topic is required.", nameof(producerTopic));
            PublishFromOutboxAsync = async (message, destination, delay, publish, ct) =>
            {
                var context = new RequestContext();
                var retry = RmqRetry.Create(message, destination, delay, RequeueTopologyPrefix, producerTopic);
                var stored = await outbox.GetAsync(retry.Id, context, cancellationToken: ct);
                if (stored.IsEmpty)
                {
                    await outbox.AddAsync(retry, context, cancellationToken: ct);
                    // Another consumer may have inserted a different delay for this delivery.
                    stored = await outbox.GetAsync(retry.Id, context, cancellationToken: ct);
                    if (stored.IsEmpty)
                        throw new ChannelFailureException($"Could not read RabbitMQ retry {retry.Id} from the outbox after insertion.");
                }
                await publish(stored, ct);
                await outbox.MarkDispatchedAsync(stored.Id, context, DateTimeOffset.UtcNow, cancellationToken: ct);
            };
        }

        internal Func<Message, ChannelName, TimeSpan, Func<Message, CancellationToken, Task>, CancellationToken, Task>? PublishFromOutboxAsync { get; private set; }

        /// <summary>
        /// The exchange used for any dead letter queue
        /// </summary>
        public Exchange? DeadLetterExchange { get; set; }
        
        /// <summary>
        /// Gets or sets the Heartbeat in seconds. Defaults to 20.
        /// </summary>
        public ushort Heartbeat { get; set; } = 20;

        /// <summary>
        /// Gets or sets whether to persist messages. Defaults to false.
        /// </summary>
        public bool PersistMessages { get; set; }

        /// <summary>
        ///     Gets or sets RabbitMq protocol timeouts, in seconds. Defaults to 20s.
        ///     <see cref="ConnectionFactory.ContinuationTimeout" /> for more information.
        /// </summary>
        public ushort ContinuationTimeout { get; set; } = 20;

        /// <summary>
        /// Gets or sets the client certificate for mutual TLS authentication.
        /// Optional - if not provided, connection will not use client certificates.
        /// Takes precedence over <see cref="ClientCertificatePath"/> if both are set.
        /// </summary>
        /// <value>The X509 client certificate.</value>
        public X509Certificate2? ClientCertificate { get; set; }

        /// <summary>
        /// Gets or sets the file path to the client certificate for mutual TLS authentication.
        /// Supports .pfx (PKCS#12) format.
        /// Optional - if not provided, connection will not use client certificates.
        /// </summary>
        /// <value>The path to the certificate file.</value>
        public string? ClientCertificatePath { get; set; }

        /// <summary>
        /// Gets or sets the password for the client certificate file.
        /// Only used when <see cref="ClientCertificatePath"/> is provided and the certificate is password-protected.
        /// </summary>
        /// <value>The certificate password.</value>
        public string? ClientCertificatePassword { get; set; }

        /// <summary>
        /// Gets or sets whether to trust self-signed server certificates during TLS handshake.
        /// When true, certificate chain validation errors are ignored.
        /// WARNING: Only use this in test/development environments. In production, use properly signed certificates.
        /// </summary>
        /// <value>True to trust self-signed certificates; otherwise false (default).</value>
        public bool TrustServerSelfSignedCertificate { get; set; } = false;
    }

    /// <summary>
    /// Class AMQPUriSpecification
    /// </summary>
    public class AmqpUriSpecification(
        Uri uri,
        int connectionRetryCount = 3,
        int retryWaitInMilliseconds = 1000,
        int circuitBreakTimeInMilliseconds = 60000)
    {
        private string? _sanitizedUri;

        /// <summary>
        /// Gets or sets the URI.
        /// </summary>
        /// <value>The URI.</value>
        public Uri Uri { get; set; } = uri;


        /// <summary>
        /// Gets or sets the retry count for when a subscription fails
        /// </summary>
        public int ConnectionRetryCount { get; set; } = connectionRetryCount;

        /// <summary>
        /// The base time in milliseconds for the exponential back-off between connection attempts.
        /// The first retry waits twice this value, the second four times, and so on.
        /// </summary>
        public int RetryWaitInMilliseconds { get; set; } = retryWaitInMilliseconds;

        /// <summary>
        /// The time in milliseconds to wait before retrying to connect again. 
        /// </summary>
        public int CircuitBreakTimeInMilliseconds { get; set; } = circuitBreakTimeInMilliseconds;

        public string GetSanitizedUri()
        {
            if (_sanitizedUri != null) return _sanitizedUri;

            var uri = Uri.ToString();
            var atIndex = uri.IndexOf('@');

            // If there's no @ symbol, there's no username/password to sanitize (e.g., mTLS with client certificates)
            if (atIndex == -1)
            {
                _sanitizedUri = uri;
                return _sanitizedUri;
            }

            var positionOfSlashSlash = uri.IndexOf("//", StringComparison.Ordinal) + 2;
            var usernameAndPassword = uri.Substring(positionOfSlashSlash, atIndex - positionOfSlashSlash);
            _sanitizedUri = uri.Replace(usernameAndPassword, "*****");

            return _sanitizedUri;
        }
    }

    /// <summary>
    /// Class Exchange.
    /// </summary>
    public class Exchange
    {
        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        /// <value>The name.</value>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the type. DefaultValue = ExchangeType.Direct
        /// </summary>
        /// <value>The type.</value>
        public string Type { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this <see cref="Exchange"/> is durable.
        /// </summary>
        /// <value><c>true</c> if durable; otherwise, <c>false</c>.</value>
        public bool Durable { get; set; }

        /// <summary>Legacy delayed-message plugin setting. Migrate ordinary delayed sends to a scheduler.</summary>
        [Obsolete("RabbitMQ delayed exchanges have been retired. Use RequeueScheduler for retries and a scheduler for ordinary delayed publishing.")]
        public bool SupportDelay { get; set; }

        public Exchange(string name, string type = ExchangeType.Direct, bool durable = false, bool supportDelay = false)
        {
            Name = name;
            Type = type;
            Durable = durable;
#pragma warning disable CS0618
            SupportDelay = supportDelay;
#pragma warning restore CS0618
        }
    }
}
