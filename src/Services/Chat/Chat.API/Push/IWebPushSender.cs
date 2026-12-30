using Chat.Storage.Documents;

namespace Chat.Api.Push;

public enum PushSendResult
{
    Sent,
    Gone,
    Failed
}

public record PushMessageOptions(TimeSpan Ttl, string Urgency, string Topic);

public interface IWebPushSender
{
    Task<PushSendResult> SendAsync(
        PushSubscriptionDocument subscription, string payload, PushMessageOptions options, CancellationToken ct);
}
