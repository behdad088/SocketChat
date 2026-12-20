using System.Text.Json.Serialization;

namespace Chat.Api.Features.StartConversation;

public record Request(
    [property: JsonPropertyName("recipient_id")]
    string RecipientId);

public record Response(
    [property: JsonPropertyName("id")]
    string ConversationId);
