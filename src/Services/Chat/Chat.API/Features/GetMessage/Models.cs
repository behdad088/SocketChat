namespace Chat.Api.Features.GetMessage;

public sealed class Request
{
    [BindFrom("MessageId")]
    [RouteParam]
    public string MessageId { get; init; } = null!;
}
