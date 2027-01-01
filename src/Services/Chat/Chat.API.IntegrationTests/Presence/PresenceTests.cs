using System.Collections.Concurrent;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Hubs;
using Chat.Api.Presence;
using Chat.Storage.Documents;
using Marten;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Presence;

[Collection(ChatApiCollection.Name)]
public class PresenceTests(ChatApiFixture fixture)
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Connect_TellsPeersTheUserIsOnline()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var online = ReceivePresence(peerConnection, user, isOnline: true);

        await using var userConnection = await fixture.ConnectUserAsync(user);

        var notification = await online.WaitAsync(ReceiveTimeout);
        notification.UserId.ShouldBe(user);
        notification.IsOnline.ShouldBeTrue();
    }

    [Fact]
    public async Task LastDisconnect_TellsPeersOffline_AndSavesLastOnline()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var userConnection = await fixture.ConnectUserAsync(user);
        var offline = ReceivePresence(peerConnection, user, isOnline: false);

        await userConnection.DisposeAsync();

        var notification = await offline.WaitAsync(ReceiveTimeout);
        var lastOnline = notification.LastOnline.ShouldNotBeNull();
        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        var profile = await session.LoadAsync<ProfileDocument>(user);
        profile.ShouldNotBeNull().LastOnline.ShouldBe(lastOnline);
    }

    [Fact]
    public async Task Presence_WithASecondDevice_StaysOnlineWhenOneLeaves()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var firstDevice = await fixture.ConnectUserAsync(user);
        await using var secondDevice = await fixture.ConnectUserAsync(user);
        var offline = ReceivePresence(peerConnection, user, isOnline: false);

        await firstDevice.DisposeAsync();

        await Task.Delay(SilenceWindow);
        offline.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Presence_WithADeviceOnAnotherInstance_StaysOnline()
    {
        var (user, peer, _) = await PeersAsync();
        await using var hostB = fixture.CreateHost();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var deviceOnA = await fixture.ConnectUserAsync(user);
        await using var deviceOnB = await fixture.ConnectAsync(hostB, TestTokens.Create(user));
        var offline = ReceivePresence(peerConnection, user, isOnline: false);

        await deviceOnA.DisposeAsync();

        await Task.Delay(SilenceWindow);
        offline.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Reconnect_WithinTheGrace_SendsNoOffline()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var userConnection = await fixture.ConnectUserAsync(user);
        var offline = ReceivePresence(peerConnection, user, isOnline: false);

        await userConnection.DisposeAsync();
        await using var reconnected = await fixture.ConnectUserAsync(user);

        await Task.Delay(SilenceWindow);
        offline.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task CrashedInstance_IsSweptOffline()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        await using var userConnection = await fixture.ConnectUserAsync(user);
        var offline = ReceivePresence(peerConnection, user, isOnline: false);

        fixture.Factory.Services.GetRequiredService<ConnectionRegistry>().Remove(userConnection.ConnectionId!);

        var notification = await offline.WaitAsync(ReceiveTimeout);
        notification.LastOnline.ShouldNotBeNull();
    }

    [Fact]
    public async Task Presence_ToAPeerInAnArchivedChat_IsSent()
    {
        var (user, peer, _) = await PeersAsync();
        await fixture.Seed.SetPreferencesAsync(peer, user, ChannelState.Archived, isPinned: null);
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var online = ReceivePresence(peerConnection, user, isOnline: true);

        await using var userConnection = await fixture.ConnectUserAsync(user);

        (await online.WaitAsync(ReceiveTimeout)).UserId.ShouldBe(user);
    }

    [Fact]
    public async Task Presence_ToSomeoneWithOnlyAnEmptyConversation_IsNotSent()
    {
        var user = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        await fixture.Seed.ConversationAsync(user, peer);
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var online = ReceivePresence(peerConnection, user, isOnline: true);

        await using var userConnection = await fixture.ConnectUserAsync(user);

        await Task.Delay(SilenceWindow);
        online.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Connect_WhenPresenceFails_StillConnects()
    {
        var (user, _, conversationId) = await PeersAsync();
        fixture.Faults.FailPresence(user);

        await using var userConnection = await fixture.ConnectUserAsync(user);

        var request = new SendMessageRequest(conversationId, "test", null, Guid.NewGuid().ToString("N"));
        var result = await userConnection.InvokeAsync<SendMessageResult>(nameof(ChatHub.SendMessage), request);
        result.MessageId.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Connect_WhenPresenceFails_IsAnnouncedOnceTheHeartbeatRestoresIt()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var online = ReceivePresence(peerConnection, user, isOnline: true);
        fixture.Faults.FailPresence(user);
        await using var userConnection = await fixture.ConnectUserAsync(user);

        fixture.Faults.RestorePresence(user);

        (await online.WaitAsync(ReceiveTimeout)).UserId.ShouldBe(user);
    }

    [Fact]
    public async Task Offline_WhenTheUserReconnectsDuringTheSweep_IsFollowedByOnline()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var received = RecordPresence(peerConnection, user);
        var userConnection = await fixture.ConnectUserAsync(user);
        await WaitForAsync(() => received.LastOrDefault()?.IsOnline == true);
        var store = fixture.Factory.Services.GetRequiredService<IPresenceStore>();
        fixture.Faults.AfterTakeDueOffline(user, () => store.ConnectAsync(user, "test"));

        await userConnection.DisposeAsync();

        await WaitForAsync(() => received.Count >= 3);
        received.Take(3).Select(notification => notification.IsOnline).ShouldBe([true, false, true]);
    }

    [Fact]
    public async Task Offline_WhenSavingLastOnlineFails_IsStillAnnounced()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var userConnection = await fixture.ConnectUserAsync(user);
        var offline = ReceivePresence(peerConnection, user, isOnline: false);
        fixture.Faults.FailLastOnline(user);

        await userConnection.DisposeAsync();

        (await offline.WaitAsync(ReceiveTimeout)).UserId.ShouldBe(user);
    }

    [Fact]
    public async Task Offline_WhenTheAnnounceFails_IsAnnouncedOnceTheClaimLapses()
    {
        var (user, peer, _) = await PeersAsync();
        await using var peerConnection = await fixture.ConnectUserAsync(peer);
        var userConnection = await fixture.ConnectUserAsync(user);
        var offline = ReceivePresence(peerConnection, user, isOnline: false);
        fixture.Faults.FailPeerLookupOnce(user);

        await userConnection.DisposeAsync();

        (await offline.WaitAsync(ReceiveTimeout)).UserId.ShouldBe(user);
        fixture.Faults.PeerLookupFailed(user).ShouldBeTrue();
    }

    [Fact]
    public async Task Sweep_TakesBatchesUntilTheDueChecksRunOut()
    {
        var store = new BatchingPresenceStore(dueCount: 250);
        var service = ActivatorUtilities.CreateInstance<PresenceService>(
            fixture.Factory.Services, (IPresenceStore)store);

        await service.SweepAsync(CancellationToken.None);

        store.Takes.ShouldBe(3);
        store.Completed.ShouldBe(250);
    }

    private async Task<(string User, string Peer, string ConversationId)> PeersAsync()
    {
        var user = await fixture.Seed.ProfileAsync();
        var peer = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(user, peer);
        await fixture.Seed.MessageAsync(conversationId, peer);
        return (user, peer, conversationId);
    }

    private static ConcurrentQueue<PresenceNotification> RecordPresence(HubConnection connection, string userId)
    {
        var received = new ConcurrentQueue<PresenceNotification>();
        connection.On<PresenceNotification>(nameof(IChatClient.PresenceChanged), notification =>
        {
            if (notification.UserId == userId)
                received.Enqueue(notification);
        });
        return received;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + ReceiveTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The expected presence notifications did not arrive.");
            await Task.Delay(50);
        }
    }

    private static Task<PresenceNotification> ReceivePresence(HubConnection connection, string userId, bool isOnline)
    {
        var received = new TaskCompletionSource<PresenceNotification>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<PresenceNotification>(nameof(IChatClient.PresenceChanged), notification =>
        {
            if (notification.UserId == userId && notification.IsOnline == isOnline)
                received.TrySetResult(notification);
        });
        return received.Task;
    }

    private sealed class BatchingPresenceStore(int dueCount) : IPresenceStore
    {
        private int _remaining = dueCount;
        private int _completed;

        public int Takes { get; private set; }

        public int Completed => _completed;

        public Task<bool> ConnectAsync(string userId, string connectionId) => Task.FromResult(false);

        public Task DisconnectAsync(string userId, string connectionId) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> RefreshAsync(IReadOnlyCollection<PresenceConnection> connections) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlySet<string>> OnlineAmongAsync(IReadOnlyCollection<string> userIds) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());

        public Task<IReadOnlyList<PresenceConnection>> ExpireConnectionsAsync(int max) =>
            Task.FromResult<IReadOnlyList<PresenceConnection>>([]);

        public Task<IReadOnlyList<DueOffline>> TakeDueOfflineAsync(int max)
        {
            Takes++;
            var count = Math.Min(max, _remaining);
            _remaining -= count;
            return Task.FromResult<IReadOnlyList<DueOffline>>(Enumerable.Range(0, count)
                .Select(_ => new DueOffline(Guid.NewGuid().ToString(), DateTimeOffset.UtcNow, 0))
                .ToList());
        }

        public Task CompleteOfflineAsync(DueOffline due)
        {
            Interlocked.Increment(ref _completed);
            return Task.CompletedTask;
        }
    }
}
