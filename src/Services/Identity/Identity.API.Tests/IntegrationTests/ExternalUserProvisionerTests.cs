using System.Security.Claims;
using Identity.API.Services.Account;
using Microsoft.AspNetCore.Identity;
using Identity.API.Models;

namespace Identity.API.Tests.IntegrationTests;

[Collection(TestCollection.Name)]
public class ExternalUserProvisionerTests(IdentityApiSpecification specification)
{
    private const string UserCreatedType = "com.socketchat.identity.user.created";

    [Fact]
    public async Task VerifiedEmailIsConfirmedAndPublished()
    {
        // Arrange
        var email = $"ext-{Guid.NewGuid():N}@test.com";
        var providerUserId = Guid.NewGuid().ToString();

        // Act
        var user = await ProvisionAsync(providerUserId,
            new Claim("email", email), new Claim("email_verified", "true"), new Claim("name", "Test User"));

        // Assert
        user.Email.ShouldBe(email);
        user.EmailConfirmed.ShouldBeTrue();
        (await UserCreatedIdsAsync()).ShouldContain(user.Id);
        using var scope = specification._factory!.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await userManager.FindByLoginAsync("Google", providerUserId))!.Id.ShouldBe(user.Id);
    }

    [Fact]
    public async Task UnverifiedEmailIsNotConfirmed()
    {
        // Act
        var user = await ProvisionAsync(Guid.NewGuid().ToString(), new Claim("email", $"ext-{Guid.NewGuid():N}@test.com"));

        // Assert
        user.EmailConfirmed.ShouldBeFalse();
        (await UserCreatedIdsAsync()).ShouldContain(user.Id);
    }

    [Fact]
    public async Task NoEmailPublishesNothing()
    {
        // Act
        var user = await ProvisionAsync(Guid.NewGuid().ToString(), new Claim("name", "Test User"));

        // Assert
        user.Email.ShouldBeNull();
        (await UserCreatedIdsAsync()).ShouldNotContain(user.Id);
    }

    private async Task<ApplicationUser> ProvisionAsync(string providerUserId, params Claim[] claims)
    {
        using var scope = specification._factory!.Services.CreateScope();
        var provisioner = scope.ServiceProvider.GetRequiredService<ExternalUserProvisioner>();
        return await provisioner.ProvisionAsync("Google", providerUserId, claims);
    }

    private async Task<List<string>> UserCreatedIdsAsync()
    {
        using var scope = specification._factory!.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var payloads = await context.OutboxMessages
            .Where(m => m.EventType == UserCreatedType)
            .Select(m => m.Payload)
            .ToListAsync();
        return payloads.Select(p => JsonDocument.Parse(p).RootElement.GetProperty("id").GetString()!).ToList();
    }
}
