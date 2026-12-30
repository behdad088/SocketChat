using System.Text.Json.Serialization;

namespace Chat.Api.Features.ListChannels;

public sealed class Request
{
    [BindFrom("archived")]
    public bool Archived { get; init; }

    [BindFrom("limit")]
    public int Limit { get; init; } = 20;

    [BindFrom("cursor")]
    public string? Cursor { get; init; }
}

public record Response(
    [property: JsonPropertyName("items")] IReadOnlyList<ChannelItem> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);

public record ChannelItem(
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("peer")] Peer Peer,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("is_pinned")] bool IsPinned,
    [property: JsonPropertyName("last_read_message_id")] string? LastReadMessageId,
    [property: JsonPropertyName("last_message_id")] string? LastMessageId,
    [property: JsonPropertyName("last_message_at")] DateTimeOffset? LastMessageAt,
    [property: JsonPropertyName("latest_message_body")] string? LatestMessageBody,
    [property: JsonPropertyName("unread_count")] int UnreadCount,
    [property: JsonPropertyName("peer_last_read_message_id")] string? PeerLastReadMessageId);

public record Peer(
    [property: JsonPropertyName("user_id")] string UserId,
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("display_name")] string DisplayName,
    [property: JsonPropertyName("profile_picture")] string? ProfilePicture,
    [property: JsonPropertyName("is_deleted")] bool IsDeleted,
    [property: JsonPropertyName("is_online")] bool IsOnline,
    [property: JsonPropertyName("last_online")] DateTimeOffset? LastOnline);
