using Chat.Api.Features;
using Chat.Storage.Documents;

namespace Chat.Api.Hubs;

public sealed record ChannelUpdatedNotification(
    string ConversationId,
    string PeerUserId,
    string State,
    bool IsPinned,
    string? LastReadMessageId,
    int UnreadCount)
{
    public static ChannelUpdatedNotification From(UserChannelDocument channel) => new(
        channel.ConversationId,
        channel.PeerUserId,
        ChannelStates.ToName(channel.State),
        channel.IsPinned,
        channel.LastReadMessageId,
        channel.TotalUnreadMessages);
}
