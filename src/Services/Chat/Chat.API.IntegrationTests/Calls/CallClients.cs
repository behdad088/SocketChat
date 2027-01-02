using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Hubs;
using Microsoft.AspNetCore.SignalR.Client;

namespace Chat.API.IntegrationTests.Calls;

public static class CallClients
{
    public static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(1);

    public static Task<StartCallResult> StartCallAsync(this HubConnection connection, string conversationId) =>
        connection.InvokeAsync<StartCallResult>(nameof(ChatHub.StartCall), new StartCallRequest(conversationId));

    public static Task RingingAsync(this HubConnection connection, string callId) =>
        connection.InvokeAsync(nameof(ChatHub.CallRinging), new CallRequest(callId));

    public static Task AcceptAsync(this HubConnection connection, string callId) =>
        connection.InvokeAsync(nameof(ChatHub.AcceptCall), new CallRequest(callId));

    public static Task DeclineAsync(this HubConnection connection, string callId) =>
        connection.InvokeAsync(nameof(ChatHub.DeclineCall), new CallRequest(callId));

    public static Task EndAsync(this HubConnection connection, string callId) =>
        connection.InvokeAsync(nameof(ChatHub.EndCall), new CallRequest(callId));

    public static Task SignalAsync(this HubConnection connection, string callId, string type, string payload) =>
        connection.InvokeAsync(nameof(ChatHub.CallSignal), new CallSignalRequest(callId, type, payload));

    public static Task ConnectedAsync(this HubConnection connection, string callId, bool relayed = false) =>
        connection.InvokeAsync(nameof(ChatHub.CallConnected), new CallConnectedRequest(callId, relayed));

    public static Task RejoinAsync(this HubConnection connection, string callId) =>
        connection.InvokeAsync(nameof(ChatHub.RejoinCall), new CallRequest(callId));

    public static async Task<string> ConnectedCallAsync(HubChat chat)
    {
        var call = await chat.SenderConnection.StartCallAsync(chat.ConversationId);
        await chat.RecipientConnection.AcceptAsync(call.CallId);
        await chat.RecipientConnection.ConnectedAsync(call.CallId);
        return call.CallId;
    }

    public static Recorded<T> Record<T>(this HubConnection connection, string method) => new(connection, method);

    public static Recorded<ChatMessageNotification> RecordEntries(this HubConnection connection) =>
        connection.Record<ChatMessageNotification>(nameof(IChatClient.MessageReceived));

    public static Task<ChatMessageNotification> WaitForEntryAsync(
        this Recorded<ChatMessageNotification> entries, string callId) =>
        entries.WaitForAsync(message => message.Kind == "call" && message.Call?.CallId == callId);
}

public sealed class Recorded<T>
{
    private readonly List<T> _items = [];

    public Recorded(HubConnection connection, string method) =>
        connection.On<T>(method, item =>
        {
            lock (_items)
                _items.Add(item);
        });

    public IReadOnlyList<T> Items
    {
        get
        {
            lock (_items)
                return _items.ToList();
        }
    }

    public async Task<T> WaitForAsync(Func<T, bool> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? CallClients.ReceiveTimeout);
        while (true)
        {
            var match = Items.FirstOrDefault(predicate);
            if (match is not null)
                return match;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No matching {typeof(T).Name} arrived.");
            await Task.Delay(20);
        }
    }

    public Task<T> WaitForAsync() => WaitForAsync(_ => true);
}
