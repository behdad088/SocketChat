using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Identity.API.Tests.SecurityTests;

[Collection(TestCollection.Name)]
public class ExternalProvidersTests(IdentityApiSpecification specification)
{
    [Fact]
    public async Task Google_IsNotRegisteredWithoutCredentials()
    {
        await using var factory = new ApiFactory(specification.PostgresConnectionString, specification.RabbitMqUri);

        (await GoogleSchemeAsync(factory)).ShouldBeNull();
    }

    [Fact]
    public async Task Google_IsRegisteredWithCredentials()
    {
        await using var factory = new ApiFactory(specification.PostgresConnectionString, specification.RabbitMqUri)
            .WithWebHostBuilder(builder => builder
                .UseSetting("Authentication:Google:ClientId", "test")
                .UseSetting("Authentication:Google:ClientSecret", "test"));

        (await GoogleSchemeAsync(factory)).ShouldNotBeNull();
    }

    private static Task<AuthenticationScheme?> GoogleSchemeAsync(WebApplicationFactory<Program> factory) =>
        factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync("Google");
}
