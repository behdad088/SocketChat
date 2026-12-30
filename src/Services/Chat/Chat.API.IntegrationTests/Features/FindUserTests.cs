using System.Net;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;

namespace Chat.API.IntegrationTests.Features;

[Collection(ChatApiCollection.Name)]
public class FindUserTests(ChatApiFixture fixture)
{
    private const string Path = "/v1/chat/users";

    [Fact]
    public async Task Find_ReturnsTheUser()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var email = NewEmail();
        var user = await fixture.Seed.ProfileAsync("Test", "User", email);

        using var body = await FindOkAsync(caller, email);

        body.RootElement.GetProperty("user_id").GetString().ShouldBe(user);
        body.RootElement.GetProperty("display_name").GetString().ShouldBe("Test User");
        body.RootElement.GetProperty("username").GetString().ShouldBe("test");
    }

    [Fact]
    public async Task Find_IgnoresCaseAndSpaces()
    {
        var caller = await fixture.Seed.ProfileAsync();
        var email = NewEmail();
        var user = await fixture.Seed.ProfileAsync(email: email);

        using var body = await FindOkAsync(caller, $"  {email.ToUpperInvariant()} ");

        body.RootElement.GetProperty("user_id").GetString().ShouldBe(user);
    }

    [Fact]
    public async Task Find_Yourself_ReturnsYou()
    {
        var email = NewEmail();
        var caller = await fixture.Seed.ProfileAsync(email: email);

        using var body = await FindOkAsync(caller, email);

        body.RootElement.GetProperty("user_id").GetString().ShouldBe(caller);
    }

    [Theory]
    [InlineData("unverified")]
    [InlineData("deleted")]
    [InlineData("unknown")]
    public async Task Find_NotFindable_Returns404(string reason)
    {
        var caller = await fixture.Seed.ProfileAsync();
        var email = NewEmail();
        if (reason == "unverified")
            await fixture.Seed.ProfileAsync(email: email, emailConfirmed: false);
        if (reason == "deleted")
            await fixture.Seed.DeleteProfileAsync(await fixture.Seed.ProfileAsync(email: email));

        (await FindAsync(caller, email)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("no at sign")]
    [InlineData("over 254 characters")]
    public async Task Find_InvalidEmail_Returns400(string invalid)
    {
        var caller = await fixture.Seed.ProfileAsync();
        var email = invalid switch
        {
            "missing" => null,
            "no at sign" => "test.test.com",
            _ => new string('a', 246) + "@test.com"
        };

        (await FindAsync(caller, email)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Find_WithoutToken_Returns401()
    {
        using var client = fixture.CreateClient();

        (await client.GetAsync($"{Path}?email={NewEmail()}")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Find_WithoutTheReadPermission_Returns403()
    {
        var caller = await fixture.Seed.ProfileAsync();

        (await FindAsync(caller, NewEmail(), [ChatPermissions.Write])).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static string NewEmail() => $"test-{Guid.NewGuid():N}@test.com";

    private async Task<HttpResponseMessage> FindAsync(string caller, string? email, string[]? permissions = null)
    {
        using var client = fixture.CreateClient(TestTokens.Create(caller, permissions: permissions));
        return await client.GetAsync(email is null ? Path : $"{Path}?email={Uri.EscapeDataString(email)}");
    }

    private async Task<JsonDocument> FindOkAsync(string caller, string email)
    {
        var response = await FindAsync(caller, email);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
