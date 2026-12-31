using Identity.API.Models;
using Identity.API.Tests.OidcFlowTests;
using Microsoft.AspNetCore.Identity;

namespace Identity.API.Tests.IntegrationTests;

[Collection(TestCollection.Name)]
public class UsersSyncApiTests(IdentityApiSpecification specification)
{
    private const string Password = "Pass123$";
    private readonly HttpClient _client = specification._factory!.CreateClient();

    [Fact]
    public async Task SyncClientObtainsATokenWithUsersReadScope()
    {
        // Act
        var result = await TokenHelper.RequestClientCredentialsTokenAsync(
            _client, "chat-profile-sync", "test-secret", "identity.users.read");

        // Assert
        result.IsError.ShouldBeFalse(result.Error ?? "Unexpected error");
        result.AccessToken.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task ListWithoutTokenIsUnauthorized()
    {
        // Act
        var response = await _client.GetAsync("/api/internal/users");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ListWithAUserTokenIsRefused()
    {
        // Arrange
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/internal/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await UserTokenAsync());

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.ShouldBeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task QueryWithAUserTokenIsRefused()
    {
        // Arrange
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/users/query")
        {
            Content = JsonContent.Create(new { ids = new[] { Guid.NewGuid().ToString() } })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await UserTokenAsync());

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.ShouldBeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ListWalksEveryUserAcrossPages()
    {
        // Arrange
        var created = new[] { await CreateUserAsync(), await CreateUserAsync(), await CreateUserAsync() };
        var token = await SyncTokenAsync();
        var seen = new List<(string Id, int Version)>();
        string? after = null;
        JsonElement page;

        // Act
        do
        {
            var url = after is null ? "/api/internal/users?limit=2" : $"/api/internal/users?limit=2&after={after}";
            page = await GetJsonAsync(url, token);
            foreach (var user in page.GetProperty("users").EnumerateArray())
                seen.Add((user.GetProperty("id").GetString()!, user.GetProperty("version").GetInt32()));
            after = page.GetProperty("next").GetString();
        } while (after is not null);

        // Assert
        seen.Select(u => u.Id).ShouldBeUnique();
        foreach (var user in created)
            seen.ShouldContain((user.Id, user.Version));
        page.GetProperty("next").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task ListLeavesOutUsersWithoutEmail()
    {
        // Arrange
        var withoutEmail = await CreateUserAsync(email: null);
        var token = await SyncTokenAsync();
        var ids = new List<string>();
        string? after = null;

        // Act
        do
        {
            var url = after is null ? "/api/internal/users" : $"/api/internal/users?after={after}";
            var page = await GetJsonAsync(url, token);
            ids.AddRange(page.GetProperty("users").EnumerateArray().Select(u => u.GetProperty("id").GetString()!));
            after = page.GetProperty("next").GetString();
        } while (after is not null);

        // Assert
        ids.ShouldNotBeEmpty();
        ids.ShouldNotContain(withoutEmail.Id);
    }

    [Fact]
    public async Task ListRejectsALimitBelowOne()
    {
        // Arrange
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/internal/users?limit=0");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await SyncTokenAsync());

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task QueryReturnsFullRecordsAndSkipsUnknownIds()
    {
        // Arrange
        var user = await CreateUserAsync();
        var token = await SyncTokenAsync();

        // Act
        var response = await QueryAsync(token, [user.Id, Guid.NewGuid().ToString()]);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var records = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        records.GetArrayLength().ShouldBe(1);
        var record = records[0];
        record.GetProperty("id").GetString().ShouldBe(user.Id);
        record.GetProperty("email").GetString().ShouldBe(user.Email);
        record.GetProperty("username").GetString().ShouldBe(user.UserName);
        record.GetProperty("name").GetString().ShouldBe("Test");
        record.GetProperty("last_name").GetString().ShouldBe("User");
        record.GetProperty("email_confirmed").GetBoolean().ShouldBeTrue();
        record.GetProperty("version").GetInt32().ShouldBe(user.Version);
    }

    [Fact]
    public async Task QueryRejectsEmptyAndMoreThan100Ids()
    {
        // Arrange
        var token = await SyncTokenAsync();
        var tooMany = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid().ToString()).ToArray();

        // Act
        var empty = await QueryAsync(token, []);
        var overLimit = await QueryAsync(token, tooMany);

        // Assert
        empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        overLimit.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<ApplicationUser> CreateUserAsync(string? email = "")
    {
        var unique = $"sync-{Guid.NewGuid():N}@test.com";
        using var scope = specification._factory!.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = unique,
            Email = email == "" ? unique : email,
            EmailConfirmed = true,
            Name = "Test",
            LastName = "User"
        };
        (await userManager.CreateAsync(user, Password)).Succeeded.ShouldBeTrue();
        return (await userManager.FindByIdAsync(user.Id))!;
    }

    private async Task<string> SyncTokenAsync()
    {
        var result = await TokenHelper.RequestClientCredentialsTokenAsync(
            _client, "chat-profile-sync", "test-secret", "identity.users.read");
        result.IsError.ShouldBeFalse(result.Error ?? "Unexpected error");
        return result.AccessToken!;
    }

    private async Task<string> UserTokenAsync()
    {
        var result = await TokenHelper.RequestPasswordTokenAsync(
            _client, "AliceSmith@email.com", Password, scopes: "openid profile IdentityServerApi");
        result.IsError.ShouldBeFalse(result.Error ?? "Unexpected error");
        return result.AccessToken!;
    }

    private async Task<JsonElement> GetJsonAsync(string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await _client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    private Task<HttpResponseMessage> QueryAsync(string token, string[] ids)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/users/query")
        {
            Content = JsonContent.Create(new { ids })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }
}
