using System;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async
{
    public class RmqPublication : Publication
    {

        /// <inheritdoc/>
        public override WireMessageMapping? WireMapping
        {
            get => base.WireMapping;
            set
            {
                RmqWireMessage.ValidateWireMapping(value);
                base.WireMapping = value;
            }
        }

        /// <summary>Customizes the AMQP properties and body after Brighter builds the outgoing message.</summary>
        /// <value>A delegate returning the <see cref="RmqWireMessage"/> to send, or <see langword="null"/> to send the message the gateway built.</value>
        public Func<Message, RmqWireMessage, RmqWireMessage>? MapToWire { get; set; }

        /// <summary>
        /// How long should we wait on shutdown for the broker to finish confirming delivery of messages.
        /// If we shut down without confirmation then messages will not be marked as sent in the Outbox
        /// and any sweeper will resend.
        /// When non-zero, this value also bounds the wait for in-flight sends to complete on shutdown.
        /// Use 0 to skip waiting for publisher confirmations; in-flight sends are still awaited with an
        /// internal 5-second fallback to avoid aborting partially-sent messages (which would otherwise
        /// be marked Dispatched in the Outbox and re-sent as duplicates), so disposal can block for up
        /// to that fallback when sends are in flight.
        /// </summary>
        public int WaitForConfirmsTimeOutInMilliseconds { get; set; } = 500;
    }
    
    /// <summary>
    /// Represents a publication for RabbitMQ (RMQ), associating a specific message type with the publication.
    /// This allows for strongly-typed publication to a RabbitMQ exchange or queue.
    /// </summary>
    /// <typeparam name="T">
    /// The type of the request (message) that this publication handles.
    /// This type must be a class and implement the <see cref="IRequest"/> interface.
    /// </typeparam>
    public class RmqPublication<T> : RmqPublication 
       where T: class, IRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RmqPublication{T}"/> class.
        /// </summary>
        public RmqPublication()
        {
            RequestType = typeof(T);
        }
    }
}
