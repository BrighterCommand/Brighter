using System;

namespace Paramore.Brighter.MessagingGateway.Postgres;

/// <summary>
/// Represents the publication configuration specific to PostgreSQL within the Brighter framework.
/// This class extends the base <see cref="Publication"/> class with PostgreSQL-specific settings
/// for customizing how messages are published to a PostgreSQL message queue.
/// </summary>
public class PostgresPublication : Publication
{
    /// <inheritdoc />
    public override WireMessageMapping? WireMapping
    {
        get => base.WireMapping;
        set => base.WireMapping = JsonWireMessage.Validate(value);
    }

    /// <summary>
    /// Customizes the string the producer writes to the queue after applying the publication rules.
    /// </summary>
    /// <remarks>The return value must be valid JSON for the queue's JSON or JSONB column.</remarks>
    /// <value>A delegate returning the queue payload, or <see langword="null"/> to send the message the gateway built.</value>
    public Func<Message, string, string>? MapToWire { get; set; }

    internal static string Encode(Message message, WireMessageMapping? mapping, Func<Message, string, string>? mapToWire, bool isRequeue = false)
    {
        var envelope = JsonWireMessage.Write(message, mapping, isRequeue: isRequeue);
        return mapToWire is null ? envelope : mapToWire(message, envelope)
            ?? throw new WireMappingException("The publication wire mapping returned a null payload.");
    }

    /// <summary>
    /// Gets or sets the schema name where the queue store table resides in the PostgreSQL database.
    /// If not explicitly set, the default schema name configured in the
    /// <see cref="PostgresMessagingGatewayConnection"/> will be used.
    /// </summary>
    public string? SchemaName { get; set; }
    
    /// <summary>
    /// Gets or sets the name of the queue store table in the PostgreSQL database.
    /// If not explicitly set, the default queue store table name configured in the
    /// <see cref="PostgresMessagingGatewayConnection"/> will be used.
    /// </summary>
    public string? QueueStoreTable { get; set; }
    
    /// <summary>
    /// Gets or sets a value indicating whether the message payload should be stored as binary JSON (JSONB)
    /// in the PostgreSQL database. Using JSONB can offer performance benefits.
    /// If not explicitly set, the default setting configured in the
    /// <see cref="PostgresMessagingGatewayConnection"/> will be used.
    /// </summary>
    public bool? BinaryMessagePayload { get; set; }
}

/// <summary>
/// Represents the publication configuration specific to PostgreSQL within the Brighter framework.
/// This class extends the base <see cref="Publication"/> class with PostgreSQL-specific settings
/// for customizing how messages are published to a PostgreSQL message queue.
/// </summary>
public class PostgresPublication<T> : PostgresPublication 
    where T : class, IRequest 
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PostgresPublication{T}"/> class.
    /// </summary>
    public PostgresPublication()
    {
        RequestType = typeof(T);
    }
}
