#region Licence

/* The MIT License (MIT)
Copyright © 2019 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Paramore.Brighter.MessagingGateway.RMQ.Sync
{
    public partial class PullConsumer : DefaultBasicConsumer
    {
        private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<RmqMessageConsumer>();
        
        //we do end up creating a second buffer to the Brighter Channel, but controlling the flow from RMQ depends
        //on us being able to buffer up to the set QoS and then pull. This matches other implementations.
        private readonly ConcurrentQueue<BasicDeliverEventArgs> _messages = new ConcurrentQueue<BasicDeliverEventArgs>();
        private volatile TaskCompletionSource<bool> _cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _purging;

        // The cancel callback follows pending deliveries; the broker's cancel reply alone is not a buffer barrier.
        internal void stopForPurge(string consumerTag)
        {
            Volatile.Write(ref _purging, true);
            Task<bool> cancelled = _cancelled.Task;

            try
            {
                Model.BasicCancel(consumerTag);
                if (!cancelled.Wait(Model.ContinuationTimeout))
                {
                    throw new TimeoutException("Timed out waiting for RabbitMQ consumer cancellation.");
                }

                while (_messages.TryDequeue(out var message))
                {
                    Model.BasicAck(message.DeliveryTag, false);
                }
            }
            catch
            {
                Model.Abort();
                throw;
            }
        }

        // OnCancel nacks the buffer on another thread. A nack sent after the channel closes makes the broker close the
        // connection, which other gateways share. In RabbitMQ.Client 6.8.1 BasicCancel can throw NullReferenceException
        // if the broker already cancelled the consumer; wait for OnCancel either way.
        internal void stopForDispose(string consumerTag)
        {
            Task<bool> cancelled = _cancelled.Task;
            try
            {
                Model.BasicCancel(consumerTag);
            }
            catch (NullReferenceException)
            {
            }

            if (!cancelled.Wait(Model.ContinuationTimeout))
            {
                Log.ReturningBufferedMessagesTimedOut(s_logger);
            }
        }

        /// <inheritdoc />
        public override void HandleModelShutdown(object model, ShutdownEventArgs reason)
        {
            base.HandleModelShutdown(model, reason);
            while (_messages.TryDequeue(out _)) { }
            _cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public PullConsumer(IModel channel, ushort batchSize)
            : base(channel)
        {
            //set the number of messages to fetch -- defaults to 1 unless set on subscription, no impact on
            //BasicGet, only works on BasicConsume
            channel.BasicQos(0, batchSize, false);
        }

        /// <summary>
        /// Used to pull from the buffer of messages delivered to us via BasicConsumer
        /// </summary>
        /// <param name="timeOut">The total time to spend waiting for the buffer to fill up to bufferSize</param>
        /// <param name="bufferSize">The size of the buffer we want to fill wit messages</param>
        /// <returns>A tuple containing: the number of messages in the buffer, and the buffer itself</returns>
        public (int, BasicDeliverEventArgs[]?) DeQueue(TimeSpan timeOut, int bufferSize)
        {
            var now = DateTime.UtcNow;
            var end = now.Add(timeOut);
            var pause = (timeOut > TimeSpan.FromMilliseconds(25)) ? Convert.ToInt32(timeOut.TotalMilliseconds) / 5 : 5;
 
            
            var buffer = new BasicDeliverEventArgs[bufferSize];
            var bufferIndex = 0;
            
            
            while (now < end && bufferIndex < bufferSize)
            {
                if (_messages.TryDequeue(out BasicDeliverEventArgs? result))
                {
                    buffer[bufferIndex] = result;
                    ++bufferIndex;
                }
                else
                {
                    Thread.Sleep(pause);
                }
                now = DateTime.UtcNow;
            }

            return bufferIndex == 0 ? (0, null) : (bufferIndex, buffer);
        }
        
         public override void HandleBasicDeliver(
            string consumerTag, 
            ulong deliveryTag, 
            bool redelivered, 
            string exchange, 
            string routingKey,
            IBasicProperties properties, 
            ReadOnlyMemory<byte> body)
        {
            //We have to copy the body, before returning, as the memory in body is pooled and may be re-used after (see base class documentation)
            //See also https://docs.microsoft.com/en-us/dotnet/standard/memory-and-spans/memory-t-usage-guidelines
            var payload = new byte[body.Length];
            body.CopyTo(payload);
            
            _messages.Enqueue(new BasicDeliverEventArgs
            {
                BasicProperties = properties,
                Body = payload,
                ConsumerTag = consumerTag,
                DeliveryTag = deliveryTag,
                Exchange = exchange,
                Redelivered = redelivered,
                RoutingKey = routingKey
            });
        }

        /// <inheritdoc />
        public override void OnCancel(params string[] consumerTags)
        {
            try
            {
                while (!Volatile.Read(ref _purging) && _messages.TryDequeue(out var message))
                {
                    Model.BasicNack(message.DeliveryTag, false, true);
                }
            }
            catch (Exception e)
            {
                Log.NackUnhandledMessagesOnShutdownFailed(s_logger, e.Message);
            }
           
            base.OnCancel(consumerTags);
            _cancelled.TrySetResult(true);
        }

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Warning, "Timed out waiting for the cancelled consumer to return its buffered messages")]
            public static partial void ReturningBufferedMessagesTimedOut(ILogger logger);

            [LoggerMessage(LogLevel.Warning, "Tried to nack unhandled messages on shutdown but failed for {ErrorMessage}")]
            public static partial void NackUnhandledMessagesOnShutdownFailed(ILogger logger, string errorMessage);
        }
   }
}

