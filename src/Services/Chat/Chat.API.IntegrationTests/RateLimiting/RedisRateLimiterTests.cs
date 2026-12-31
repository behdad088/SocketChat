using System.Globalization;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests.RateLimiting;

// The script reads Redis time, so these tests wait on the real clock.
[Collection(ChatApiCollection.Name)]
public class RedisRateLimiterTests(ChatApiFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private ConnectionMultiplexer _redis = null!;

    public async Task InitializeAsync() =>
        _redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);

    public async Task DisposeAsync() => await _redis.DisposeAsync();

    [Fact]
    public async Task Take_FullJar_AllowsTheCapacityThenRefuses()
    {
        var limiter = Limiter(new RateLimitOptions { Edit = Jar(3, Hour) });
        var user = NewUser();

        for (var i = 0; i < 3; i++)
            (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeTrue();

        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeFalse();
    }

    [Fact]
    public async Task Take_Refused_RetryAfterIsTheTimeToTheNextToken()
    {
        var limiter = Limiter(new RateLimitOptions { Edit = Jar(1, TimeSpan.FromSeconds(10)) });
        var user = NewUser();
        await limiter.TakeAsync(user, RateLimitedAction.Edit);

        var refused = await limiter.TakeAsync(user, RateLimitedAction.Edit);

        refused.IsAllowed.ShouldBeFalse();
        refused.RetryAfter.ShouldBeGreaterThan(TimeSpan.FromSeconds(9));
        refused.RetryAfter.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Take_AfterARefillInterval_AllowsAgain()
    {
        var limiter = Limiter(new RateLimitOptions { Edit = Jar(1, TimeSpan.FromMilliseconds(200)) });
        var user = NewUser();
        await limiter.TakeAsync(user, RateLimitedAction.Edit);
        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeFalse();

        await Task.Delay(300);

        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeTrue();
    }

    [Fact]
    public async Task Take_NeverRefillsAboveTheCapacity()
    {
        var limiter = Limiter(new RateLimitOptions { Edit = Jar(2, TimeSpan.FromMilliseconds(50)) });
        var user = NewUser();
        await limiter.TakeAsync(user, RateLimitedAction.Edit);

        await Task.Delay(500);

        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeTrue();
        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeTrue();
        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeFalse();
    }

    [Fact]
    public async Task Take_KeepsFractionalTokens()
    {
        var limiter = Limiter(new RateLimitOptions { Edit = Jar(2, TimeSpan.FromSeconds(4)) });
        var user = NewUser();
        await limiter.TakeAsync(user, RateLimitedAction.Edit);
        await limiter.TakeAsync(user, RateLimitedAction.Edit);

        // 6 s at one token per 4 s: 1.5 tokens, so one take leaves half a token and a wait of about 2 s. A jar that
        // dropped the fraction would wait the whole 4 s.
        await Task.Delay(TimeSpan.FromSeconds(6));

        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeTrue();
        var refused = await limiter.TakeAsync(user, RateLimitedAction.Edit);
        refused.IsAllowed.ShouldBeFalse();
        refused.RetryAfter.ShouldBeGreaterThan(TimeSpan.Zero);
        refused.RetryAfter.ShouldBeLessThanOrEqualTo(TimeSpan.FromMilliseconds(2500));
    }

    [Fact]
    public async Task Take_TwoJars_RefusesWhenEitherIsEmpty_AndTakesFromNeither()
    {
        var limiter = Limiter(new RateLimitOptions { SendBurst = Jar(5, Hour), SendHourly = Jar(2, Hour) });
        var user = NewUser();
        await limiter.TakeAsync(user, RateLimitedAction.Send);
        await limiter.TakeAsync(user, RateLimitedAction.Send);

        var refused = await limiter.TakeAsync(user, RateLimitedAction.Send);

        refused.IsAllowed.ShouldBeFalse();
        refused.RetryAfter.ShouldBeGreaterThan(TimeSpan.FromMinutes(59));
        var tokens = await _redis.GetDatabase().HashGetAsync(RedisRateLimiter.JarKey(user, "send-burst"), "tokens");
        double.Parse(tokens.ToString(), CultureInfo.InvariantCulture).ShouldBe(3, 0.01);
    }

    [Fact]
    public async Task Take_UsersHaveSeparateJars()
    {
        var limiter = Limiter(new RateLimitOptions { Edit = Jar(1, Hour) });
        await limiter.TakeAsync(NewUser(), RateLimitedAction.Edit);

        (await limiter.TakeAsync(NewUser(), RateLimitedAction.Edit)).IsAllowed.ShouldBeTrue();
    }

    [Fact]
    public async Task Take_ActionsHaveSeparateJars()
    {
        var limiter = Limiter(new RateLimitOptions
        {
            Edit = Jar(1, Hour), LookupMinute = Jar(5, Hour), LookupDaily = Jar(5, Hour)
        });
        var user = NewUser();
        await limiter.TakeAsync(user, RateLimitedAction.Edit);
        (await limiter.TakeAsync(user, RateLimitedAction.Edit)).IsAllowed.ShouldBeFalse();

        (await limiter.TakeAsync(user, RateLimitedAction.Lookup)).IsAllowed.ShouldBeTrue();
    }

    [Fact]
    public async Task Take_ExpiresTheKeyWhenTheJarWouldBeFull()
    {
        var limiter = Limiter(new RateLimitOptions { Edit = Jar(2, TimeSpan.FromSeconds(10)) });
        var user = NewUser();

        await limiter.TakeAsync(user, RateLimitedAction.Edit);

        var ttl = await _redis.GetDatabase().KeyTimeToLiveAsync(RedisRateLimiter.JarKey(user, "edit"));
        ttl.ShouldNotBeNull();
        ttl.Value.ShouldBeGreaterThan(TimeSpan.FromSeconds(9));
        ttl.Value.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Take_RedisUnavailable_Allows()
    {
        await using var unreachable = await ConnectionMultiplexer.ConnectAsync(
            "localhost:1,abortConnect=false,connectTimeout=200,syncTimeout=200,asyncTimeout=200");
        var limiter = new RedisRateLimiter(
            unreachable, Options.Create(new RateLimitOptions()), NullLogger<RedisRateLimiter>.Instance);

        (await limiter.TakeAsync(NewUser(), RateLimitedAction.Send)).IsAllowed.ShouldBeTrue();
    }

    private RedisRateLimiter Limiter(RateLimitOptions options) =>
        new(_redis, Options.Create(options), NullLogger<RedisRateLimiter>.Instance);

    private static JarOptions Jar(int capacity, TimeSpan refillEvery) =>
        new() { Capacity = capacity, RefillEvery = refillEvery };

    private static string NewUser() => Ulid.NewUlid().ToString();
}
