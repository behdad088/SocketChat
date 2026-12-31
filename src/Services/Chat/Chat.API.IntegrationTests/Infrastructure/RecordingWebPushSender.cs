using System.Collections.Concurrent;
using Chat.Api.Push;
using Chat.Storage.Documents;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed record SentPush(PushSubscriptionDocument Subscription, string Payload, PushMessageOptions Options);

// Shared by every host of the fixture; tests look only at their own endpoints.
public sealed class RecordingWebPushSender : IWebPushSender
{
    private readonly ConcurrentQueue<SentPush> _sent = new();
    private readonly ConcurrentDictionary<string, PushSendResult> _results = new();
    private readonly ConcurrentDictionary<string, byte> _throwing = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _blocked = new();

    public void Respond(string endpoint, PushSendResult result) => _results[endpoint] = result;

    public void Throw(string endpoint) => _throwing[endpoint] = 0;

    public void Block(string endpoint) =>
        _blocked[endpoint] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release(string endpoint)
    {
        if (_blocked.TryRemove(endpoint, out var gate))
            gate.TrySetResult();
    }

    public IReadOnlyList<SentPush> SentTo(string endpoint) =>
        _sent.Where(push => push.Subscription.Endpoint == endpoint).ToList();

    public async Task<SentPush> WaitForAsync(string endpoint)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            if (SentTo(endpoint) is [var first, ..])
                return first;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Nothing was pushed to {endpoint}.");
            await Task.Delay(50);
        }
    }

    public async Task<PushSendResult> SendAsync(
        PushSubscriptionDocument subscription, string payload, PushMessageOptions options, CancellationToken ct)
    {
        _sent.Enqueue(new SentPush(subscription, payload, options));
        if (_blocked.TryGetValue(subscription.Endpoint, out var gate))
            await gate.Task;
        if (_throwing.ContainsKey(subscription.Endpoint))
            throw new HttpRequestException("test");
        return _results.GetValueOrDefault(subscription.Endpoint, PushSendResult.Sent);
    }
}
