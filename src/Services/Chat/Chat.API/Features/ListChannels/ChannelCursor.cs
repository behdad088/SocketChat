using System.Buffers.Text;
using System.Text;
using Chat.Storage.Queries;

namespace Chat.Api.Features.ListChannels;

// Base64url of "{1|0}.{LastMessageId}": the pinned flag, then the ULID of the page's last chat.
public static class ChannelCursor
{
    public static string Encode(ChatListCursor cursor) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{(cursor.IsPinned ? 1 : 0)}.{cursor.LastMessageId}"));

    public static bool TryDecode(string? value, out ChatListCursor cursor)
    {
        cursor = null!;
        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(value));
        }
        catch (FormatException)
        {
            return false;
        }

        var parts = decoded.Split('.');
        if (parts is not [var flag and ("0" or "1"), var lastMessageId] || !ChatValidation.IsUppercaseUlid(lastMessageId))
            return false;

        cursor = new ChatListCursor(flag == "1", lastMessageId);
        return true;
    }
}
