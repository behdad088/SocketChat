namespace Chat.Api.Features.GetChannelByConversation;

public sealed class Request
{
    [BindFrom("ConversationId")]
    [RouteParam]
    public string ConversationId { get; init; } = null!;
}
