namespace Chat.Api.Features.GetMessage;

public sealed class Request
{
    [BindFrom("MessageId")]
    public string MessageId { get; init; } = null!;
}
