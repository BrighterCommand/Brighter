#region Licence
/* The MIT License (MIT)
Copyright © 2017 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using ServiceStack.Redis;

namespace Paramore.Brighter.MessagingGateway.Redis
{
    public class RedisMessageGateway
    {
        private const string NEXT_ID = "nextid";

        internal long IncrementMessageCounter(IRedisClient client)
            => client.IncrementValue(Topic + "." + NEXT_ID);

        internal ValueTask<long> IncrementMessageCounterAsync(IRedisClientAsync client, CancellationToken cancellationToken)
            => client.IncrementValueAsync(Topic + "." + NEXT_ID, cancellationToken);

        protected TimeSpan MessageTimeToLive;
        protected RoutingKey Topic;
        private readonly RedisMessagingGatewayConfiguration _gatewayConfiguration;

        /// <summary>The Redis connection pool owned by this gateway instance; not shared across instances.</summary>
        protected readonly Lazy<RedisManagerPool> Pool;

        protected RedisMessageGateway(RedisMessagingGatewayConfiguration redisMessagingGatewayConfiguration, RoutingKey topic)
        {
            _gatewayConfiguration = redisMessagingGatewayConfiguration;
            Topic = topic;

            Pool = new Lazy<RedisManagerPool>(() =>
            {
                OverrideRedisClientDefaults();

                return new RedisManagerPool(_gatewayConfiguration.RedisConnectionString, new RedisPoolConfig());
            });
        }

        // <summary>
        /// Creates a plain/text JSON representation of the message
        /// </summary>
        /// <param name="message">The Brighter message to convert</param>
        /// <returns></returns>
        protected static string CreateRedisMessage(Message message)
        {
            //Convert the message into something we can put out via Redis i.e. a string
            using var redisMessageFactory = new RedisMessagePublisher();
            string redisMessage = redisMessageFactory.Create(message);
            return redisMessage;
        }

        internal static string CreateRedisMessage(Message message, WireMessageMapping? mapping, Func<Message, string, string>? mapToWire, bool isRequeue = false)
        {
            var envelope = JsonWireMessage.Write(message, mapping, CreateRedisMessage, isRequeue: isRequeue);
            return mapToWire is null ? envelope : mapToWire(message, envelope)
                ?? throw new InvalidOperationException("The publication wire mapping returned a null payload.");
        }
        
        /// <summary>
        /// Dispose of this instance's pool of connections to Redis.
        /// </summary>
        protected virtual void DisposePool()
        {
            if (Pool.IsValueCreated)
                Pool.Value.Dispose();
        }

        /// <summary>
        /// Dispose of this instance's pool of connections to Redis.
        /// </summary>
        protected virtual async ValueTask DisposePoolAsync()
        {
            if (Pool.IsValueCreated)
                await ((IAsyncDisposable)Pool.Value).DisposeAsync();
        }
        
        /// <summary>
        /// Service Stack Redis provides global (static) configuration settings for how Redis behaves.
        /// We want to be able to override the defaults (or leave them if we think they are appropriate
        /// We run this as part of lazy initialization, as these are static and so we want to enforce the idea
        /// that you are globally setting them for any worker that runs in the same process
        /// A client could also set RedisConfig values directly in their own code, if preferred.
        /// Our preference is to hide the global nature of that config inside this Lazy initialization
        /// </summary>
        protected void OverrideRedisClientDefaults()
        {
            if (_gatewayConfiguration.BackoffMultiplier.HasValue)
                RedisConfig.BackOffMultiplier = _gatewayConfiguration.BackoffMultiplier.Value;

            if (_gatewayConfiguration.DeactivatedClientsExpiry.HasValue)
                RedisConfig.DeactivatedClientsExpiry = _gatewayConfiguration.DeactivatedClientsExpiry.Value;

            if (_gatewayConfiguration.DefaultConnectTimeout.HasValue)
                RedisConfig.DefaultConnectTimeout = _gatewayConfiguration.DefaultConnectTimeout.Value;

            if (_gatewayConfiguration.DefaultIdleTimeOutSecs.HasValue)
                RedisConfig.DefaultIdleTimeOutSecs = _gatewayConfiguration.DefaultIdleTimeOutSecs.Value;

            if (_gatewayConfiguration.DefaultReceiveTimeout.HasValue)
                RedisConfig.DefaultReceiveTimeout = _gatewayConfiguration.DefaultReceiveTimeout.Value;

            if (_gatewayConfiguration.DefaultRetryTimeout.HasValue)
                RedisConfig.DefaultRetryTimeout = _gatewayConfiguration.DefaultRetryTimeout.Value;

            if (_gatewayConfiguration.DefaultSendTimeout.HasValue)
                RedisConfig.DefaultSendTimeout = _gatewayConfiguration.DefaultSendTimeout.Value;

            if (_gatewayConfiguration.DisableVerboseLogging.HasValue)
                RedisConfig.EnableVerboseLogging = !_gatewayConfiguration.DisableVerboseLogging.Value;

            if (_gatewayConfiguration.HostLookupTimeoutMs.HasValue)
                RedisConfig.HostLookupTimeoutMs = _gatewayConfiguration.HostLookupTimeoutMs.Value;

            RedisConfig.DefaultMaxPoolSize = _gatewayConfiguration.MaxPoolSize;

            if (_gatewayConfiguration.MessageTimeToLive.HasValue) 
                MessageTimeToLive = _gatewayConfiguration.MessageTimeToLive.Value;
            
            if (_gatewayConfiguration is { VerifyMasterConnections: not null })
                RedisConfig.VerifyMasterConnections = _gatewayConfiguration.VerifyMasterConnections.Value;
        }
        
        /// <summary>
        /// Store the actual message content to Redis - we only want one copy, regardless of number of queues
        /// </summary>
        /// <param name="client">The subscription to Redis</param>
        /// <param name="redisMessage">The message to write to Redis</param>
        /// <param name="msgId">The id to store it under</param>
        protected void StoreMessage(IRedisClient client, string redisMessage, long msgId)
        {
            //we store the message at topic + msg id
            var key = Topic + "." + msgId.ToString();
            client.SetValue(key, redisMessage, MessageTimeToLive);
        }
        
        /// <summary>
        /// Store the actual message content to Redis - we only want one copy, regardless of number of queues
        /// </summary>
        /// <param name="client">The subscription to Redis</param>
        /// <param name="redisMessage">The message to write to Redis</param>
        /// <param name="msgId">The id to store it under</param>
        protected async Task StoreMessageAsync(IRedisClientAsync client, string redisMessage, long msgId)
        {
            //we store the message at topic + msg id
            var key = Topic + "." + msgId.ToString();
            await client.SetValueAsync(key, redisMessage, MessageTimeToLive);
        }

   }
}
