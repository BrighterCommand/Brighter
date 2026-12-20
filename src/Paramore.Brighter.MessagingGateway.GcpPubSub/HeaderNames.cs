namespace Paramore.Brighter.MessagingGateway.GcpPubSub;

/// <summary>
/// The header names
/// </summary>
public static class HeaderNames
{
    internal static readonly (WireField Field, string Name)[] OptionalWireHeaders =
    [
        (WireField.CorrelationId, CorrelationId),
        (WireField.ReplyTo, ReplyTo),
        (WireField.Subject, Subject),
        (WireField.DataSchema, DataSchema),
        (WireField.TraceParent, TraceParent),
        (WireField.TraceState, TraceState),
        (WireField.Baggage, Baggage),
    ];

    internal static void ValidateWireMapping(WireMessageMapping? mapping)
    {
        mapping?.Gateway.ValidateHeaders("GcpPubSub", key => key is "ReceiptHandle" or "googclient_deliveryattempt" or HandledCount, RequiredField);
    }

    private static WireField? RequiredField(string key) => key switch
    {
        MessageType => WireField.MessageType,
        Topic => WireField.Topic,
        ContentType => WireField.ContentType,
        PartitionKey => WireField.PartitionKey,
        Source => WireField.Source,
        Type => WireField.Type,
        SpecVersion => WireField.SpecVersion,
        Id => WireField.MessageId,
        Timestamp => WireField.TimeStamp,
        _ => null
    };

    /// <summary>
    /// The message type
    /// </summary>
    public const string MessageType = "MessageType";

    /// <summary>
    /// The correlation id
    /// </summary>
    public const string CorrelationId = "CorrelationId";

    /// <summary>
    /// The topic
    /// </summary>
    public const string Topic = "Topic";

    /// <summary>
    /// The handled count
    /// </summary>
    public const string HandledCount = "HandledCount";

    /// <summary>
    /// The message identifier
    /// </summary>
    public const string Id = "ce-id";

    /// <summary>
    /// The content-type
    /// </summary>
    public const string ContentType = "ce-datacontenttype";

    /// <summary>
    /// The timestamp
    /// </summary>
    public const string Timestamp = "ce-time";

    /// <summary>
    /// The reply-to topic
    /// </summary>
    public const string ReplyTo = "ReplyTo";

    /// <summary>
    /// The subject
    /// </summary>
    public const string Subject = "ce-subject";

    /// <summary>
    /// The spec version 
    /// </summary>
    public const string SpecVersion = "ce-specversion";

    /// <summary>
    /// The type 
    /// </summary>
    public const string Type = "ce-type";

    /// <summary>
    /// The source 
    /// </summary>
    public const string Source = "ce-source";

    /// <summary>
    /// The data schema 
    /// </summary>
    public const string DataSchema = "ce-dataschema";
    
    /// <summary>
    /// The Trace Parent 
    /// </summary>
    public const string TraceParent = "ce-traceparent";
    
    /// <summary>
    /// The Trace State 
    /// </summary>
    public const string TraceState = "ce-tracestate";
    
    /// <summary>
    /// The Baggage
    /// </summary>
    public const string Baggage = "ce-baggage";

    /// <summary>
    /// The partition key
    /// </summary>
    public const string PartitionKey = "ce-partitionkey";
}
