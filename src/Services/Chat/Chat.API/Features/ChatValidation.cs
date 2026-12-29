using FluentValidation;

namespace Chat.Api.Features;

public static class ChatValidation
{
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(1);

    private static readonly byte[] MaxRandomness = Enumerable.Repeat(byte.MaxValue, 10).ToArray();

    public static IRuleBuilderOptions<T, string?> MustBeUppercaseUlid<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(ChannelStates.IsUppercaseUlid)
            .WithMessage((_, value) => $"{value} is not an uppercase ULID.");

    // Compared as strings against the largest ULID of the last allowed millisecond, because Ulid.Time throws for
    // timestamps past year 9999, which a valid 26-character ULID can still encode.
    public static IRuleBuilderOptions<T, string?> MustNotBeFromTheFuture<T>(
        this IRuleBuilder<T, string?> rule, Func<TimeProvider> clock) =>
        rule.Must(id => string.CompareOrdinal(id, LatestAllowedId(clock().GetUtcNow())) <= 0)
            .WithMessage((_, value) => $"{value} is from the future.");

    private static string LatestAllowedId(DateTimeOffset now) =>
        Ulid.NewUlid(now + MaxClockAhead, MaxRandomness).ToString();
}
