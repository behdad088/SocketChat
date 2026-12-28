using Microsoft.AspNetCore.SignalR.Client;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed record HubChat(
    string Sender,
    string Recipient,
    string ConversationId,
    HubConnection SenderConnection,
    HubConnection RecipientConnection) : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await SenderConnection.DisposeAsync();
        await RecipientConnection.DisposeAsync();
    }
}

public static class HubChats
{
    public static async Task<HubChat> ChatAsync(this ChatApiFixture fixture)
    {
        var sender = await fixture.Seed.ProfileAsync();
        var recipient = await fixture.Seed.ProfileAsync();
        var conversationId = await fixture.Seed.ConversationAsync(sender, recipient);
        return new HubChat(
            sender, recipient, conversationId,
            await fixture.ConnectUserAsync(sender), await fixture.ConnectUserAsync(recipient));
    }

    public static async Task<HubConnection> ConnectUserAsync(this ChatApiFixture fixture, string userId)
    {
        var connection = await fixture.ConnectAsync(fixture.Factory, TestTokens.Create(userId));
        await fixture.WaitForUserSubscribersAsync(userId, hosts: 1);
        return connection;
    }

    // Returns once the server has cancelled serverToken, or after 2 s when serverToken ignores the disconnect.
    public static async Task StopAndAwaitAbortAsync(this HubConnection connection, CancellationToken serverToken)
    {
        _ = connection.StopAsync();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), serverToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public static Task<T> Receive<T>(this HubConnection connection, string method)
    {
        var received = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<T>(method, notification => received.TrySetResult(notification));
        return received.Task;
    }
}
