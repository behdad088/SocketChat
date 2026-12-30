using System.Net;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Push;
using Chat.Storage.Documents;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Chat.API.IntegrationTests.Push;

public class WebPushSenderTests
{
    private static readonly PushSubscriptionDocument Subscription = new()
    {
        Id = "test",
        UserId = "test",
        Endpoint = "https://push.test/endpoint",
        // Any P-256 public key works as the browser's key here.
        P256dh = TestWebPush.PublicKey,
        Auth = "tBHItJI5svbpez7KI4CCXg"
    };

    private static readonly PushMessageOptions MessageOptions = new(TimeSpan.FromDays(1), "high", "01KX6WMD905AN68KKFWQVDNCHZ");

    [Theory]
    [InlineData(HttpStatusCode.Created, PushSendResult.Sent)]
    [InlineData(HttpStatusCode.NotFound, PushSendResult.Gone)]
    [InlineData(HttpStatusCode.Gone, PushSendResult.Gone)]
    [InlineData(HttpStatusCode.BadRequest, PushSendResult.Failed)]
    public async Task Send_MapsThePushServiceResponse(HttpStatusCode status, PushSendResult expected)
    {
        var handler = new RecordingHandler(status);

        var result = await SenderFor(handler).SendAsync(Subscription, "{}", MessageOptions, CancellationToken.None);

        result.ShouldBe(expected);
    }

    [Fact]
    public async Task Send_SetsTtlUrgencyAndTopic()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created);

        await SenderFor(handler).SendAsync(Subscription, "{}", MessageOptions, CancellationToken.None);

        var request = handler.Requests.ShouldHaveSingleItem();
        request.RequestUri.ShouldBe(new Uri(Subscription.Endpoint));
        request.Headers.GetValues("TTL").ShouldBe(["86400"]);
        request.Headers.GetValues("Urgency").ShouldBe(["high"]);
        request.Headers.GetValues("Topic").ShouldBe([MessageOptions.Topic]);
    }

    private static WebPushSender SenderFor(HttpMessageHandler handler) => new(
        new HttpClient(handler),
        Options.Create(new WebPushOptions
        {
            PublicKey = TestWebPush.PublicKey,
            PrivateKey = TestWebPush.PrivateKey,
            Subject = TestWebPush.Subject
        }),
        NullLogger<WebPushSender>.Instance);

    private sealed class RecordingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
