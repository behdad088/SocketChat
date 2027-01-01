using System.Text.Json.Serialization;
using Chat.Storage.Documents;

namespace Chat.Api.Features;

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
    [property: JsonPropertyName("peer_last_read_message_id")] string? PeerLastReadMessageId,
    [property: JsonPropertyName("latest_call")] LatestCallResponse? LatestCall);

public record LatestCallResponse(
    [property: JsonPropertyName("caller_id")] string CallerId,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("duration_seconds")] int? DurationSeconds);

public record Peer(
    [property: JsonPropertyName("user_id")] string UserId,
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("display_name")] string DisplayName,
    [property: JsonPropertyName("profile_picture")] string? ProfilePicture,
    [property: JsonPropertyName("is_deleted")] bool IsDeleted,
    [property: JsonPropertyName("is_online")] bool IsOnline,
    [property: JsonPropertyName("last_online")] DateTimeOffset? LastOnline);

public static class ChannelItems
{
    public static ChannelItem ToItem(
        UserChannelDocument channel, ProfileDocument? profile, bool isOnline, string? peerLastRead) => new(
        channel.ConversationId,
        ToPeer(channel.PeerUserId, profile, isOnline),
        ChannelStates.ToName(channel.State),
        channel.IsPinned,
        channel.LastReadMessageId,
        channel.LastMessageId,
        channel.LastMessageAt,
        channel.LatestMessageBody,
        channel.TotalUnreadMessages,
        peerLastRead,
        channel.LatestCall is null
            ? null
            : new LatestCallResponse(
                channel.LatestCall.CallerId, channel.LatestCall.Outcome, channel.LatestCall.DurationSeconds));

    private static Peer ToPeer(string userId, ProfileDocument? profile, bool isOnline) => profile is null
        ? new Peer(userId, null, ProfileNames.DeletedUser, null, true, false, null)
        : new Peer(
            userId,
            profile.Username,
            ProfileNames.DisplayName(profile),
            profile.ProfilePicture,
            false,
            isOnline,
            profile.LastOnline);
}
