using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Hubs;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Marten;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class SettingsTests(ChatApiFixture fixture)
{
    private const string Path = "/v1/chat/settings";

    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Get_WithoutADocument_ReturnsReadReceiptsOn()
    {
        var caller = await fixture.Seed.ProfileAsync();
        using var client = fixture.CreateClient(TestTokens.Create(caller));

        var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadReceiptsOf(response)).ShouldBeTrue();
    }

    [Fact]
    public async Task Put_SavesAndReturnsTheSetting()
    {
        var caller = await fixture.Seed.ProfileAsync();

        var response = await PutAsync(caller, new { read_receipts = false });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadReceiptsOf(response)).ShouldBeFalse();
        using var client = fixture.CreateClient(TestTokens.Create(caller));
        (await ReadReceiptsOf(await client.GetAsync(Path))).ShouldBeFalse();
    }

    [Fact]
    public async Task Put_PushesSettingsUpdatedToTheUsersDevices()
    {
        var caller = await fixture.Seed.ProfileAsync();
        await using var first = await fixture.ConnectUserAsync(caller);
        await using var second = await fixture.ConnectUserAsync(caller);
        var firstReceived = first.Receive<SettingsNotification>(nameof(IChatClient.SettingsUpdated));
        var secondReceived = second.Receive<SettingsNotification>(nameof(IChatClient.SettingsUpdated));

        (await PutAsync(caller, new { read_receipts = false })).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await firstReceived.WaitAsync(ReceiveTimeout)).ShouldBe(new SettingsNotification(false));
        (await secondReceived.WaitAsync(ReceiveTimeout)).ShouldBe(new SettingsNotification(false));
    }

    [Fact]
    public async Task Put_WithAMissingValue_Returns400()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await PutAsync(caller, new { })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Put_WithoutTheWritePermission_Returns403()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await PutAsync(caller, new { read_receipts = false }, [ChatPermissions.Read]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Put_ByADeletedUser_Returns403()
    {
        var caller = await fixture.Seed.ProfileAsync();
        await fixture.Seed.DeleteProfileAsync(caller);

        (await PutAsync(caller, new { read_receipts = false })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        (await session.LoadAsync<UserSettingsDocument>(caller)).ShouldBeNull();
    }

    [Fact]
    public async Task Put_WhenTheAccountIsDeletedDuringTheSave_LeavesNoSettings()
    {
        var caller = await fixture.Seed.ProfileAsync();
        await using var host = fixture.CreateHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<SetReadReceipts>(provider =>
            {
                var set = provider.GetRequiredService<SetReadReceiptsCommand>().Execute;
                return async (session, parameters, ct) =>
                {
                    await fixture.Seed.DeleteProfileAsync(caller);
                    return await set(session, parameters, ct);
                };
            })));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Create(caller));

        using var response = await client.PutAsJsonAsync(Path, new { read_receipts = false });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        (await session.LoadAsync<UserSettingsDocument>(caller)).ShouldBeNull();
    }

    private async Task<HttpResponseMessage> PutAsync(string caller, object body, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.PutAsJsonAsync(Path, body);
    }

    private static async Task<bool> ReadReceiptsOf(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("read_receipts").GetBoolean();
    }
}
