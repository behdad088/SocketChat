using Identity.API.Models;
using Microsoft.AspNetCore.Identity;

namespace Identity.API.Tests.IntegrationTests;

[Collection(TestCollection.Name)]
public class SeedingTests(IdentityApiSpecification specification)
{
    private const string UserCreatedType = "com.socketchat.identity.user.created";

    [Fact]
    public async Task SeedingGivesAliceAndBobFixedIds()
    {
        // Arrange
        using var scope = specification._factory!.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        // Act
        var alice = await userManager.FindByEmailAsync("AliceSmith@email.com");
        var bob = await userManager.FindByEmailAsync("BobSmith@email.com");

        // Assert
        alice!.Id.ShouldBe(UsersSeed.AliceId);
        bob!.Id.ShouldBe(UsersSeed.BobId);
    }

    [Fact]
    public async Task SeedingEnqueuesUserCreatedForAliceAndBob()
    {
        // Act
        var ids = await UserCreatedIdsAsync();

        // Assert
        ids.ShouldContain(UsersSeed.AliceId);
        ids.ShouldContain(UsersSeed.BobId);
    }

    [Fact]
    public async Task SeedingAgainCreatesNothing()
    {
        // Arrange
        using var scope = specification._factory!.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = await context.Users.CountAsync();
        var outbox = await context.OutboxMessages.CountAsync();
        var roleClaims = await context.RoleClaims.CountAsync();

        // Act
        await scope.ServiceProvider.GetRequiredService<IDbSeeder<ApplicationDbContext>>().SeedAsync(context);

        // Assert
        (await context.Users.CountAsync()).ShouldBe(users);
        (await context.OutboxMessages.CountAsync()).ShouldBe(outbox);
        (await context.RoleClaims.CountAsync()).ShouldBe(roleClaims);
    }

    [Fact]
    public async Task RestartKeepsExistingUsers()
    {
        // Arrange
        var email = $"restart-{Guid.NewGuid():N}@test.com";
        var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = email, Email = email };
        using (var scope = specification._factory!.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            (await userManager.CreateAsync(user, "Pass123$")).Succeeded.ShouldBeTrue();
        }

        // Act
        await using var restarted = new ApiFactory(specification.PostgresConnectionString, specification.RabbitMqUri);
        using var restartedScope = restarted.Services.CreateScope();

        // Assert
        var restartedUsers = restartedScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await restartedUsers.FindByIdAsync(user.Id)).ShouldNotBeNull();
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
