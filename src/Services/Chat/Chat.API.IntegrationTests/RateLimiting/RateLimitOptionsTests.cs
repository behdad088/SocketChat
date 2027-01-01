using Chat.Api.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Chat.API.IntegrationTests.RateLimiting;

public class RateLimitOptionsTests
{
    [Theory]
    [InlineData("RateLimits:Edit:Capacity", "0")]
    [InlineData("RateLimits:NewChat:RefillEvery", "00:00:00")]
    [InlineData("RateLimits:Requests:RefillEvery", "00:00:00.0005")]
    [InlineData("RateLimits:Typing:Capacity", "0")]
    public void StartupValidation_RejectsAJarThatCanNeverAllow(string key, string value)
    {
        var validator = Validator(new Dictionary<string, string?> { [key] = value });

        Should.Throw<OptionsValidationException>(() => validator.Validate());
    }

    [Fact]
    public void StartupValidation_AcceptsTheDefaults()
    {
        Should.NotThrow(() => Validator([]).Validate());
    }

    private static IStartupValidator Validator(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddChatRateLimits(configuration)
            .BuildServiceProvider()
            .GetRequiredService<IStartupValidator>();
    }
}
