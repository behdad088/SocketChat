using Microsoft.AspNetCore.SignalR;

namespace Chat.API.IntegrationTests.Infrastructure;

public static class HubAssertions
{
    // SignalR prefixes the server's HubException message with the invocation it failed in.
    public static async Task ShouldFailWithAsync(this Task call, string code)
    {
        var exception = await Should.ThrowAsync<HubException>(call);
        exception.Message.ShouldEndWith($": {code}");
    }
}
