using System.Net;
using Chat.Storage.Documents;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Options;

namespace Chat.Api.Push;

public sealed class WebPushSender(
    HttpClient httpClient,
    IOptions<WebPushOptions> options,
    ILogger<WebPushSender> logger) : IWebPushSender
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // Sending runs inside the MessageProcessed consumer: never wait out a push service's Retry-After there.
    private readonly Lazy<PushServiceClient> _client = new(() => new PushServiceClient(httpClient)
    {
        AutoRetryAfter = false,
        DefaultAuthentication = new VapidAuthentication(options.Value.PublicKey, options.Value.PrivateKey)
        {
            Subject = options.Value.Subject
        }
    });

    public async Task<PushSendResult> SendAsync(
        PushSubscriptionDocument subscription, string payload, PushMessageOptions pushOptions, CancellationToken ct)
    {
        var target = new PushSubscription { Endpoint = subscription.Endpoint };
        target.SetKey(PushEncryptionKeyName.P256DH, subscription.P256dh);
        target.SetKey(PushEncryptionKeyName.Auth, subscription.Auth);
        var message = new PushMessage(payload)
        {
            TimeToLive = (int)pushOptions.Ttl.TotalSeconds,
            Urgency = ToUrgency(pushOptions.Urgency),
            Topic = pushOptions.Topic
        };

        try
        {
            await _client.Value.RequestPushMessageDeliveryAsync(target, message, ct);
            return PushSendResult.Sent;
        }
        catch (PushServiceClientException exception)
            when (exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return PushSendResult.Gone;
        }
        catch (Exception exception) when (exception is PushServiceClientException or HttpRequestException)
        {
            logger.LogWarning(exception, "Push service refused subscription {SubscriptionId}", subscription.Id);
            return PushSendResult.Failed;
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Push service timed out for subscription {SubscriptionId}", subscription.Id);
            return PushSendResult.Failed;
        }
    }

    private static PushMessageUrgency ToUrgency(string urgency) => urgency switch
    {
        "very-low" => PushMessageUrgency.VeryLow,
        "low" => PushMessageUrgency.Low,
        "high" => PushMessageUrgency.High,
        _ => PushMessageUrgency.Normal
    };
}
