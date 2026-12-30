namespace Chat.Api.Features.GetChannelByConversation;

public sealed class Request
{
    [BindFrom("ConversationId")]
    public string ConversationId { get; init; } = null!;
}
