using System.Net;
using System.Net.Http.Headers;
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

    private static readonly PushMessageOptions MessageOptions =
        new(TimeSpan.FromDays(1), "high", "01KX6WMD905AN68KKFWQVDNCHZ");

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

    [Fact]
    public async Task Send_WhenThePushServiceAsksToRetryLater_FailsWithoutWaiting()
    {
        var handler = new RecordingHandler(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(1)) }
        });

        var result = await SenderFor(handler).SendAsync(Subscription, "{}", MessageOptions, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        result.ShouldBe(PushSendResult.Failed);
        handler.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Send_WhenThePushServiceTimesOut_Fails()
    {
        var handler = new RecordingHandler(() => throw new TaskCanceledException("test"));

        var result = await SenderFor(handler).SendAsync(Subscription, "{}", MessageOptions, CancellationToken.None);

        result.ShouldBe(PushSendResult.Failed);
    }

    [Fact]
    public async Task Send_WhenCancelled_Throws()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created);

        await Should.ThrowAsync<OperationCanceledException>(() =>
            SenderFor(handler).SendAsync(Subscription, "{}", MessageOptions, new CancellationToken(true)));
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

    private sealed class RecordingHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public RecordingHandler(HttpStatusCode status) : this(() => new HttpResponseMessage(status))
        {
        }

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(respond());
        }
    }
}
