using Identity.API.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Identity.API.Tests.UnitTests;

public class IdentityRateLimitsTests
{
    [Theory]
    [InlineData("RateLimits:TokenPerMinute", "0")]
    [InlineData("RateLimits:LoginNamePerMinute", "-1")]
    [InlineData("ForwardedHeaders:KnownProxies:0", "web")]
    public void StartupValidation_RejectsASettingThatBreaksRequests(string key, string value)
    {
        var validator = Validator(new Dictionary<string, string?> { [key] = value });

        Should.Throw<OptionsValidationException>(() => validator.Validate());
    }

    [Fact]
    public void StartupValidation_AcceptsTheDefaultsAndAProxyAddress()
    {
        var validator = Validator(new Dictionary<string, string?> { ["ForwardedHeaders:KnownProxies:0"] = "172.28.0.10" });

        Should.NotThrow(() => validator.Validate());
    }

    private static IStartupValidator Validator(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration);
        return services.AddIdentityRateLimits(configuration)
            .BuildServiceProvider()
            .GetRequiredService<IStartupValidator>();
    }
}
