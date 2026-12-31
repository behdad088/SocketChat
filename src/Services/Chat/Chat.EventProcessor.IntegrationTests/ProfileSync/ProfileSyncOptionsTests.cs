using Chat.EventProcessor.ProfileSync;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

namespace Chat.EventProcessor.IntegrationTests.ProfileSync;

public class ProfileSyncOptionsTests
{
    private static readonly Dictionary<string, string?> Valid = new()
    {
        ["ProfileSync:IdentityBaseAddress"] = "https://identity.test",
        ["ProfileSync:ClientSecret"] = "test-secret"
    };

    [Theory]
    [InlineData("ProfileSync:ClientSecret", "")]
    [InlineData("ProfileSync:IdentityBaseAddress", "identity")]
    [InlineData("ProfileSync:Interval", "00:00:00.5")]
    [InlineData("ProfileSync:EraseGuardPercent", "101")]
    public void StartupValidation_RejectsUnusableSettings(string key, string value)
    {
        var validator = Validator(new Dictionary<string, string?>(Valid) { [key] = value });

        Should.Throw<OptionsValidationException>(() => validator.Validate());
    }

    [Fact]
    public void StartupValidation_AcceptsAnAddressAndASecret()
    {
        Should.NotThrow(() => Validator(Valid).Validate());
    }

    private static IStartupValidator Validator(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddLogging()
            .AddProfileSync(configuration, new HostingEnvironment { EnvironmentName = Environments.Production })
            .BuildServiceProvider()
            .GetRequiredService<IStartupValidator>();
    }
}
