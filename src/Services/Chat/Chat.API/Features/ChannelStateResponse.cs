using System.Text.Json.Serialization;
using Chat.Storage.Documents;

namespace Chat.Api.Features;

public sealed record ChannelStateResponse(
    [property: JsonPropertyName("conversation_id")] string ConversationId,
    [property: JsonPropertyName("peer_user_id")] string PeerUserId,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("is_pinned")] bool IsPinned,
    [property: JsonPropertyName("last_read_message_id")] string? LastReadMessageId,
    [property: JsonPropertyName("unread_count")] int UnreadCount,
    [property: JsonPropertyName("peer_last_read_message_id")] string? PeerLastReadMessageId)
{
    public static ChannelStateResponse From(UserChannelDocument channel, string? peerLastReadMessageId) => new(
        channel.ConversationId,
        channel.PeerUserId,
        ChannelStates.ToName(channel.State),
        channel.IsPinned,
        channel.LastReadMessageId,
        channel.TotalUnreadMessages,
        peerLastReadMessageId);
}
