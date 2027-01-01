using System.Net.Http.Json;
using Identity.API.Tests.OidcFlowTests;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Identity.API.Tests.SecurityTests;

// RateLimitApiFactory allows 3 token requests per address and 2 tries per login name a minute. Every test calls from
// its own addresses, so no two tests share a window.
[Collection(TestCollection.Name)]
public class PerCallerRateLimitTests(IdentityApiSpecification specification) : IAsyncLifetime
{
    private RateLimitApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new RateLimitApiFactory(specification.PostgresConnectionString, specification.RabbitMqUri);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Login_TwoClientAddresses_HaveSeparateWindows()
    {
        // PermitLimit 10 per minute: the eleventh request from one address is rejected.
        using var first = Client("10.0.1.1");
        for (var i = 0; i < 10; i++)
            (await first.GetAsync("/Account/Login")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await first.GetAsync("/Account/Login")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        using var second = Client("10.0.1.2");
        (await second.GetAsync("/Account/Login")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForwardedFor_FromTheKnownProxy_IsTheClient()
    {
        // PermitLimit 5 per minute: the sixth request for one forwarded address is rejected.
        using var proxy = Client(RateLimitApiFactory.KnownProxy);
        for (var i = 0; i < 5; i++)
            (await RegisterPageAsync(proxy, "203.0.113.1")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RegisterPageAsync(proxy, "203.0.113.1")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        (await RegisterPageAsync(proxy, "203.0.113.2")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForwardedFor_FromAnUnknownAddress_IsIgnored()
    {
        using var client = Client("10.0.1.3");
        for (var i = 0; i < 5; i++)
            (await RegisterPageAsync(client, $"203.0.113.{10 + i}")).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await RegisterPageAsync(client, "203.0.113.20")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Token_OverThePerClientLimit_Returns429()
    {
        using var client = Client("10.0.1.4");
        for (var i = 0; i < 3; i++)
            (await PasswordGrantAsync(client, $"test-{Guid.NewGuid():N}@test.com"))
                .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await PasswordGrantAsync(client, $"test-{Guid.NewGuid():N}@test.com"))
            .StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task PasswordGrant_OverTheLoginNameLimit_Returns429_WhileAnotherNameSignsIn()
    {
        (await PasswordGrantAsync(Client("10.0.1.5"), "test-limit@test.com"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PasswordGrantAsync(Client("10.0.1.6"), "test-limit@test.com"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await PasswordGrantAsync(Client("10.0.1.7"), " Test-Limit@Test.com "))
            .StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        var signedIn = await TokenHelper.RequestPasswordTokenAsync(Client("10.0.1.8"), "AliceSmith@email.com", "Pass123$");
        signedIn.IsError.ShouldBeFalse(signedIn.Error);
    }

    [Fact]
    public async Task OtherGrants_AreNotCountedPerLoginName()
    {
        using var client = Client("10.0.1.9");
        for (var i = 0; i < 3; i++)
        {
            var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = "postman-client-password",
                    ["refresh_token"] = "test",
                    ["username"] = "test-refresh@test.com"
                }));
            response.StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        }

        (await PasswordGrantAsync(Client("10.0.1.10"), "test-refresh@test.com"))
            .StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task ForgotPasswordApi_OverTheLoginNameLimit_Returns429()
    {
        (await ForgotPasswordAsync(Client("10.0.1.11"))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ForgotPasswordAsync(Client("10.0.1.12"))).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await ForgotPasswordAsync(Client("10.0.1.13"))).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task LoginPage_OverTheLoginNameLimit_Returns429()
    {
        var form = () => new Dictionary<string, string>
        {
            ["Input.Username"] = "test-page@test.com",
            ["Input.Password"] = "Wrong123$",
            ["Input.Button"] = "login",
            ["Input.RememberLogin"] = "false"
        };
        (await AntiForgeryHelper.PostFormAsync(Client("10.0.1.14"), "/Account/Login", form()))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AntiForgeryHelper.PostFormAsync(Client("10.0.1.15"), "/Account/Login", form()))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        (await AntiForgeryHelper.PostFormAsync(Client("10.0.1.16"), "/Account/Login", form()))
            .StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task ForgotPasswordPage_OverTheLoginNameLimit_Returns429()
    {
        var form = () => new Dictionary<string, string> { ["Input.Email"] = "test-page-forgot@test.com" };
        (await AntiForgeryHelper.PostFormAsync(Client("10.0.1.17"), "/Account/ForgotPassword", form()))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AntiForgeryHelper.PostFormAsync(Client("10.0.1.18"), "/Account/ForgotPassword", form()))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        (await AntiForgeryHelper.PostFormAsync(Client("10.0.1.19"), "/Account/ForgotPassword", form()))
            .StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task PasswordGrant_WithAMalformedMultipartForm_Returns400InvalidRequest()
    {
        using var client = Client("10.0.1.20");
        using var content = new StringContent("test");
        content.Headers.ContentType = new MediaTypeHeaderValue("multipart/form-data");

        using var response = await client.PostAsync("/connect/token", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        response.Headers.Pragma.ToString().ShouldBe("no-cache");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("error").GetString().ShouldBe("invalid_request");
    }

    private HttpClient Client(string remoteIp)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Add(RateLimitApiFactory.RemoteIpHeader, remoteIp);
        return client;
    }

    private static Task<HttpResponseMessage> RegisterPageAsync(HttpClient client, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/Account/Register");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PasswordGrantAsync(HttpClient client, string username) =>
        client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "postman-client-password",
            ["username"] = username,
            ["password"] = "Wrong123$",
            ["scope"] = "openid profile chat"
        }));

    private static Task<HttpResponseMessage> ForgotPasswordAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/account/forgot-password", new { email = "test-forgot@test.com" });
}
