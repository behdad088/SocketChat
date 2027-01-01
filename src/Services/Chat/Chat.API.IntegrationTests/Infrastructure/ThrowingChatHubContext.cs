using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class ThrowingChatHubContext : IHubContext<ChatHub, IChatClient>
{
    public IHubClients<IChatClient> Clients { get; } = new ThrowingClients();

    public IGroupManager Groups => throw new InvalidOperationException("Test hub context.");

    private sealed class ThrowingClients : IHubClients<IChatClient>
    {
        private static readonly IChatClient Client = new ThrowingClient();

        public IChatClient All => Client;

        public IChatClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => Client;

        IChatClient IHubClients<IChatClient>.Client(string connectionId) => Client;

        public IChatClient Clients(IReadOnlyList<string> connectionIds) => Client;

        public IChatClient Group(string groupName) => Client;

        public IChatClient Groups(IReadOnlyList<string> groupNames) => Client;

        public IChatClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Client;

        public IChatClient User(string userId) => Client;

        public IChatClient Users(IReadOnlyList<string> userIds) => Client;
    }

    private sealed class ThrowingClient : IChatClient
    {
        public Task MessageProcessed(MessageProcessedNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task ChannelUpdated(ChannelUpdatedNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task MessageReceived(ChatMessageNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task MessageUpdated(ChatMessageNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task PresenceChanged(PresenceNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task ReadReceipt(ReadReceiptNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task SettingsUpdated(SettingsNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task TypingChanged(TypingNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task IncomingCall(IncomingCallNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task CallAccepted(CallAcceptedNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task CallSignal(CallSignalNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task CallUpdated(CallUpdatedNotification notification) =>
            throw new InvalidOperationException("Test hub context.");

        public Task CallEnded(CallEndedNotification notification) =>
            throw new InvalidOperationException("Test hub context.");
    }
}
