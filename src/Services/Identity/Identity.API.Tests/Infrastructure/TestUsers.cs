using Identity.API.Models;
using Microsoft.AspNetCore.Identity;

namespace Identity.API.Tests.Infrastructure;

internal static class TestUsers
{
    public const string Password = "Pass123$";

    public static async Task<ApplicationUser> CreateConfirmedAsync(IServiceProvider services, string prefix = "test")
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@test.com";
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };
        (await userManager.CreateAsync(user, Password)).Succeeded.ShouldBeTrue();
        return user;
    }
}
