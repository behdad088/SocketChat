using System.Security.Claims;
using Duende.IdentityModel;
using Identity.API.Data;
using Identity.API.Messaging.Events;
using Identity.API.Messaging.Outbox;
using Identity.API.Models;
using Microsoft.AspNetCore.Identity;

namespace Identity.API.Services.Account;

public sealed class ExternalUserProvisioner(
    UserManager<ApplicationUser> userManager,
    ApplicationDbContext dbContext,
    IOutboxWriter outboxWriter)
{
    public async Task<ApplicationUser> ProvisionAsync(
        string provider,
        string providerUserId,
        IReadOnlyCollection<Claim> claims)
    {
        var sub = Guid.NewGuid().ToString();
        var user = new ApplicationUser
        {
            Id = sub,
            // External users sign in through the provider, so the user name only has to be unique.
            UserName = sub,
            Email = Find(claims, JwtClaimTypes.Email, ClaimTypes.Email),
            EmailConfirmed = bool.TryParse(Find(claims, JwtClaimTypes.EmailVerified), out var verified) && verified
        };

        var name = DisplayName(claims);

        // UserManager saves after every operation, so the user and its UserCreated row share a transaction.
        await using var transaction = await dbContext.Database.BeginTransactionAsync();

        ThrowIfFailed(await userManager.CreateAsync(user));
        if (name is not null)
            ThrowIfFailed(await userManager.AddClaimsAsync(user, [new Claim(JwtClaimTypes.Name, name)]));
        ThrowIfFailed(await userManager.AddLoginAsync(user, new UserLoginInfo(provider, providerUserId, provider)));

        if (!string.IsNullOrEmpty(user.Email))
        {
            var occurredAt = DateTimeOffset.UtcNow;
            outboxWriter.Enqueue(UserCreatedEvent.FromUser(user, occurredAt), occurredAt);
            await dbContext.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return user;
    }

    private static string? DisplayName(IReadOnlyCollection<Claim> claims)
    {
        var name = Find(claims, JwtClaimTypes.Name, ClaimTypes.Name);
        if (name is not null)
            return name;

        var first = Find(claims, JwtClaimTypes.GivenName, ClaimTypes.GivenName);
        var last = Find(claims, JwtClaimTypes.FamilyName, ClaimTypes.Surname);
        return first is not null && last is not null ? $"{first} {last}" : first ?? last;
    }

    private static string? Find(IReadOnlyCollection<Claim> claims, params string[] types) =>
        types.Select(type => claims.FirstOrDefault(c => c.Type == type)?.Value).FirstOrDefault(v => v is not null);

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(result.Errors.First().Description);
    }
}
