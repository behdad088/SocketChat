using System.Security.Claims;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Authentication;

[Collection(ChatApiCollection.Name)]
public class PolicyTests(ChatApiFixture fixture)
{
    private IAuthorizationService Authorization =>
        fixture.Factory.Services.GetRequiredService<IAuthorizationService>();

    [Theory]
    [InlineData(ChatPolicies.CanRead, new[] { ChatPermissions.Read }, true)]
    [InlineData(ChatPolicies.CanRead, new[] { ChatPermissions.Write }, false)]
    [InlineData(ChatPolicies.CanWrite, new[] { ChatPermissions.Read }, false)]
    [InlineData(ChatPolicies.CanWrite, new[] { ChatPermissions.Read, ChatPermissions.Write }, true)]
    public async Task Policy_RequiresItsPermission(string policy, string[] permissions, bool allowed)
    {
        var user = User(["openid", ChatPermissions.Scope], permissions);

        (await Authorization.AuthorizeAsync(user, policy)).Succeeded.ShouldBe(allowed);
    }

    [Theory]
    [InlineData(ChatPolicies.CanRead)]
    [InlineData(ChatPolicies.CanWrite)]
    public async Task Policies_WithoutTheChatScope_Deny(string policy)
    {
        var user = User(["openid"], [ChatPermissions.Read, ChatPermissions.Write]);

        (await Authorization.AuthorizeAsync(user, policy)).Succeeded.ShouldBeFalse();
    }

    [Fact]
    public async Task Policies_AcceptASpaceSeparatedScope()
    {
        var user = User(["openid chat"], [ChatPermissions.Read]);

        (await Authorization.AuthorizeAsync(user, ChatPolicies.CanRead)).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void UserId_ReturnsTheSubClaim()
    {
        User([ChatPermissions.Scope], [ChatPermissions.Read]).UserId().ShouldBe("test-user-1");
    }

    [Fact]
    public void UserId_WithoutASubClaim_Throws()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scope", ChatPermissions.Scope)], "test"));

        Should.Throw<InvalidOperationException>(() => user.UserId());
    }

    private static ClaimsPrincipal User(string[] scopes, string[] permissions)
    {
        var claims = new List<Claim> { new("sub", "test-user-1") };
        claims.AddRange(scopes.Select(scope => new Claim("scope", scope)));
        claims.AddRange(permissions.Select(permission => new Claim(ChatPermissions.ClaimType, permission)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }
}
