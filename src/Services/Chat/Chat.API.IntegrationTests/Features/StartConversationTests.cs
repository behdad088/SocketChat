using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Chat.Api.Redis;
using Chat.Storage.Queries;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class StartConversationTests(ChatApiFixture fixture)
{
    private const string Path = "/v1/chat/conversations";

    [Fact]
    public async Task Start_WithANewRecipient_Returns201AndTheConversationId()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var recipient = await fixture.Seed.ProfileAsync();

        var response = await StartAsync(caller, recipient);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = await ConversationIdAsync(response);
        Ulid.TryParse(id, out var ulid).ShouldBeTrue();
        ulid.ToString().ShouldBe(id);
        await using var session = fixture.Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        var channel = await fixture.Factory.Services.GetRequiredService<GetChannel>()(
            session, new GetChannelParameters(caller, recipient), CancellationToken.None);
        channel.ShouldBeOfType<GetChannelResult.Success>().Channel.ConversationId.ShouldBe(id);
    }

    [Fact]
    public async Task Start_CachesTheParticipants()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var recipient = await fixture.Seed.ProfileAsync();

        var id = await ConversationIdAsync(await StartAsync(caller, recipient));

        var cache = fixture.Factory.Services.GetRequiredService<IConversationMembershipCache>();
        (await cache.GetAsync(id)).ShouldNotBeNull().ShouldBe([caller, recipient], ignoreOrder: true);
    }

    [Fact]
    public async Task Start_Again_FromEitherSide_Returns200AndTheSameId()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var recipient = await fixture.Seed.ProfileAsync();
        var id = await ConversationIdAsync(await StartAsync(caller, recipient));

        var again = await StartAsync(caller, recipient);
        var fromRecipient = await StartAsync(recipient, caller);

        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ConversationIdAsync(again)).ShouldBe(id);
        fromRecipient.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ConversationIdAsync(fromRecipient)).ShouldBe(id);
    }

    [Fact]
    public async Task Start_WithARecipientWithoutAProfile_Returns404()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await StartAsync(caller, Guid.NewGuid().ToString())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Start_WithADeletedRecipient_Returns404()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var recipient = await fixture.Seed.ProfileAsync();
        await fixture.Seed.DeleteProfileAsync(recipient);

        (await StartAsync(caller, recipient)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Start_WhenTheCallerHasNoProfile_Returns201()
    {
        var recipient = await fixture.Seed.ProfileAsync();

        (await StartAsync(Guid.NewGuid().ToString(), recipient)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Start_WithYourself_Returns400()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await StartAsync(caller, caller)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Start_WithARecipientThatIsNotAGuid_Returns400()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await StartAsync(caller, "test")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Start_WithAnEmptyBody_Returns400()
    {
        var caller = await fixture.Seed.ProfileAsync();
        using var client = fixture.CreateClient(TestTokens.Create(caller));

        (await client.PostAsync(Path, new StringContent(string.Empty, Encoding.UTF8, "application/json")))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Start_WithMalformedJson_Returns400()
    {
        var caller = await fixture.Seed.ProfileAsync();
        using var client = fixture.CreateClient(TestTokens.Create(caller));

        (await client.PostAsync(Path, new StringContent("{\"recipient_id\":", Encoding.UTF8, "application/json")))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Start_WithoutTheWritePermission_Returns403()
    {
        var recipient = await fixture.Seed.ProfileAsync();

        (await StartAsync(Guid.NewGuid().ToString(), recipient, [ChatPermissions.Read]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Start_WithoutTheReadPermission_Returns403()
    {
        var recipient = await fixture.Seed.ProfileAsync();

        (await StartAsync(Guid.NewGuid().ToString(), recipient, [ChatPermissions.Write]))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Start_ByBothUsersAtOnce_ReturnsOneConversation()
    {
        for (var round = 0; round < 10; round++)
        {
            var userA = await fixture.Seed.ProfileAsync();
            var userB = await fixture.Seed.ProfileAsync();

            var responses = await Task.WhenAll(StartAsync(userA, userB), StartAsync(userB, userA));

            responses.Select(r => r.StatusCode).OrderBy(s => s)
                .ShouldBe([HttpStatusCode.OK, HttpStatusCode.Created]);
            (await ConversationIdAsync(responses[0])).ShouldBe(await ConversationIdAsync(responses[1]));
        }
    }

    private async Task<HttpResponseMessage> StartAsync(string caller, string recipient, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.PostAsJsonAsync(Path, new { recipient_id = recipient });
    }

    private static async Task<string> ConversationIdAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetString().ShouldNotBeNull();
    }
}
