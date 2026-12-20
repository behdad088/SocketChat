using System.Text.Json.Serialization;

namespace Chat.Messaging;

// The CloudEvents 1.0 envelope SocketChat services exchange as raw JSON on RabbitMQ:
//
// | JSON            | Value                                              |
// |-----------------|----------------------------------------------------|
// | id              | the event id, a UUID                               |
// | type            | com.socketchat.<service>.<entity>.<action>         |
// | source          | urn:socketchat:<service>                           |
// | specversion     | 1.0                                                |
// | datacontenttype | application/json                                   |
// | time            | when the event happened, ISO 8601                  |
// | data            | the event, snake_case                              |
// | traceparent     | W3C trace context of the publish span, if any      |
// | tracestate      | W3C trace state, if any                            |
public sealed record CloudEvent<TEvent> where TEvent : class
{
    [JsonPropertyName("id")] public string? Id { get; init; }
    [JsonPropertyName("type")] public string? Type { get; init; }
    [JsonPropertyName("source")] public string? Source { get; init; }
    [JsonPropertyName("specversion")] public string? SpecVersion { get; init; }
    [JsonPropertyName("datacontenttype")] public string? DataContentType { get; init; }
    [JsonPropertyName("time")] public DateTimeOffset? Time { get; init; }
    [JsonPropertyName("data")] public TEvent? Data { get; init; }

    [JsonPropertyName("traceparent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceParent { get; set; }

    [JsonPropertyName("tracestate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceState { get; set; }
}
