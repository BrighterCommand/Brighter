namespace Paramore.Brighter.MessagingGateway.RocketMQ;

/// <summary>
/// The name of default header names
/// </summary>
public static class HeaderNames
{
    internal static readonly (WireField Field, string Name)[] OptionalWireHeaders =
    [
        (WireField.CorrelationId, CorrelationId),
        (WireField.ReplyTo, ReplyTo),
        (WireField.Subject, Subject),
        (WireField.DataSchema, DataSchema),
        (WireField.DataRef, DataRef),
        (WireField.TraceParent, TraceParent),
        (WireField.TraceState, TraceState),
        (WireField.Baggage, Baggage),
    ];

    internal static void ValidateWireMapping(WireMessageMapping? mapping)
    {
        if (mapping == null) return;
        mapping.ValidateDistinctBagAndAttributeTargets();
        mapping.ValidateBagKeys(ValidateKey);
        mapping.ValidateBagTargets(ValidateTarget);
        mapping.ValidateAttributes((field, key) =>
        {
            ValidateKey(key);
            ValidateTarget(field, key);
        });
    }

    private static void ValidateKey(string key)
    {
        if (MessageHeader.IsLocalHeader(key) || key is "ReceiptHandle" or HandledCount or Keys or Tag)
            throw new ConfigurationException($"'{key}' is reserved for RocketMQ delivery.");
    }

    private static void ValidateTarget(WireField field, string key)
    {
        var owner = key switch
        {
            MessageType => WireField.MessageType,
            MessageId => WireField.MessageId,
            Topic => WireField.Topic,
            ContentType => WireField.ContentType,
            Source => WireField.Source,
            TimeStamp => WireField.TimeStamp,
            Type => WireField.Type,
            SpecVersion => WireField.SpecVersion,
            DataContentType => WireField.ContentType,
            _ => null
        };
        if (owner != null && field != owner)
            throw new ConfigurationException($"The wire header '{key}' is required by the gateway.");
    }

    /// <summary>
    /// The message key
    /// </summary>
    /// <remarks>
    /// If not set, Brighter will set the message id
    /// </remarks>
    public const string Keys = "Brighter-RocketMQ-Keys";
    
    /// <summary>
    /// The message tag 
    /// </summary>
    /// <remarks>
    /// If not set, Brighter will set the tag in the <see cref="RocketMqPublication.Tag"/>
    /// </remarks>
    public const string Tag = "Brighter-RocketMQ-Tag";
    
    /// <summary>
    /// The message type
    /// </summary>
    public const string MessageType = "MessageType";
    
    /// <summary>
    /// The message identifier
    /// </summary>
    public const string MessageId = "CE_id";
    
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
    /// The time stamp
    /// </summary>
    public const string TimeStamp = "CE_time";
    
    /// <summary>
    /// The subject
    /// </summary>
    public const string Subject = "CE_subject";
    
    /// <summary>
    /// The reply to
    /// </summary>
    public const string ReplyTo = "ReplyTo";
    
    /// <summary>
    /// The content type
    /// </summary>
    public const string ContentType = "Content-Type";
    
    /// <summary>
    /// The Content-Type
    /// </summary>
    public const string DataContentType = "CE_contenttype";
    
    /// <summary>
    /// The source 
    /// </summary>
    public const string Source = "CE_source";
    
    /// <summary>
    /// The spec version 
    /// </summary>
    public const string SpecVersion = "CE_specversion";
    
    /// <summary>
    /// The type 
    /// </summary>
    public const string Type = "CE_type";
    
    /// <summary>
    /// The data schema
    /// </summary>
    public const string DataSchema = "CE_dataschema";

    /// <summary>
    /// The data ref
    /// </summary>
    public const string DataRef = "CE_dataref";
    
    /// <summary>
    /// The trace parent
    /// </summary>
    public const string TraceParent = "CE_traceparent";
    
    /// <summary>
    /// The trace state 
    /// </summary>
    public const string TraceState = "CE_tracestate";
    
    /// <summary>
    /// The baggage 
    /// </summary>
    public const string Baggage = "CE_baggage";
}
