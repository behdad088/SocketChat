using System.Security.Claims;
using Duende.IdentityModel;
using Identity.API.Data;
using Identity.API.Messaging.Events;
using Identity.API.Messaging.Outbox;
using Identity.API.Models;
using Microsoft.AspNetCore.Identity;

namespace Identity.API;

public class UsersSeed(
    ILogger<UsersSeed> logger,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IOutboxWriter outboxWriter) : IDbSeeder<ApplicationDbContext>
{
    public const string AliceId = "a11ce000-0000-4000-8000-000000000001";
    public const string BobId = "b0b00000-0000-4000-8000-000000000002";

    public async Task SeedAsync(ApplicationDbContext context)
    {
        await AddRolesAsync();

        await AddUserAsync(
            context,
            new ApplicationUser
            {
                Id = AliceId,
                UserName = "AliceSmith@email.com",
                Email = "AliceSmith@email.com",
                EmailConfirmed = true,
                LastName = "Smith",
                Name = "Alice",
                PhoneNumber = "0724423456"
            },
            Config.Roles.Customer,
            [
                new Claim(JwtClaimTypes.Name, "Alice Smith"),
                new Claim(JwtClaimTypes.GivenName, "Alice"),
                new Claim(JwtClaimTypes.FamilyName, "Smith"),
                new Claim(JwtClaimTypes.WebSite, "http://alice.example.com")
            ]);

        await AddUserAsync(
            context,
            new ApplicationUser
            {
                Id = BobId,
                UserName = "BobSmith@email.com",
                Email = "BobSmith@email.com",
                EmailConfirmed = true,
                LastName = "Smith",
                Name = "Bob",
                PhoneNumber = "0724456789"
            },
            Config.Roles.Admin,
            [
                new Claim(JwtClaimTypes.Name, "Bob Smith"),
                new Claim(JwtClaimTypes.GivenName, "Bob"),
                new Claim(JwtClaimTypes.FamilyName, "Smith"),
                new Claim(JwtClaimTypes.WebSite, "http://bob.example.com"),
                new Claim("location", "somewhere")
            ]);
    }

    private async Task AddUserAsync(
        ApplicationDbContext context,
        ApplicationUser user,
        string role,
        Claim[] claims)
    {
        if (await userManager.FindByIdAsync(user.Id) is not null)
            return;

        if (await userManager.FindByEmailAsync(user.Email!) is not null)
        {
            logger.LogWarning(
                "Seed user {Email} exists under another id, so it is not seeded as {UserId}; " +
                "run docker compose down -v once to start from a clean database",
                user.Email,
                user.Id);
            return;
        }

        // UserManager saves after every operation, so the user and its UserCreated row share a transaction.
        await using var transaction = await context.Database.BeginTransactionAsync();

        ThrowIfFailed(await userManager.CreateAsync(user, "Pass123$"));
        ThrowIfFailed(await userManager.AddToRoleAsync(user, role));
        ThrowIfFailed(await userManager.AddClaimsAsync(user, claims));

        var occurredAt = DateTimeOffset.UtcNow;
        outboxWriter.Enqueue(UserCreatedEvent.FromUser(user, occurredAt), occurredAt);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();

        logger.LogInformation("Seeded {Email}", user.Email);
    }

    private async Task AddRolesAsync()
    {
        foreach (var name in new[] { Config.Roles.Admin, Config.Roles.Customer })
        {
            if (!await roleManager.RoleExistsAsync(name))
                ThrowIfFailed(await roleManager.CreateAsync(new IdentityRole(name)));
        }

        foreach (var (policy, roles) in Config.RolePolicyDefinitions.PolicyToRoles)
        {
            foreach (var name in roles)
            {
                var role = await roleManager.FindByNameAsync(name);
                if (role is null)
                    continue;

                var existing = await roleManager.GetClaimsAsync(role);
                if (!existing.Any(c => c.Type == "permissions" && c.Value == policy))
                    ThrowIfFailed(await roleManager.AddClaimAsync(role, new Claim("permissions", policy)));
            }
        }
    }

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(result.Errors.First().Description);
    }
}
