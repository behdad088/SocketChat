using FluentValidation;

namespace Chat.Api.Features;

public static class ChatValidation
{
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(1);

    private static readonly byte[] MaxRandomness = Enumerable.Repeat(byte.MaxValue, 10).ToArray();

    public static bool IsUppercaseUlid(string? value) =>
        Ulid.TryParse(value, out var ulid) && ulid.ToString() == value;

    // User ids are the lowercase hyphenated form Identity issues; any other spelling of the same GUID matches no row.
    public static bool IsCanonicalGuid(string? value) =>
        Guid.TryParseExact(value, "D", out var guid) && guid.ToString() == value;

    public static IRuleBuilderOptions<T, string?> MustBeUppercaseUlid<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(IsUppercaseUlid)
            .WithMessage((_, value) => $"{value} is not an uppercase ULID.");

    public static IRuleBuilderOptions<T, string?> MustBeCanonicalGuid<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(IsCanonicalGuid)
            .WithMessage((_, value) => $"{value} is not a lowercase UUID.");

    // Compared as strings against the largest ULID of the last allowed millisecond, because Ulid.Time throws for
    // timestamps past year 9999, which a valid 26-character ULID can still encode.
    public static IRuleBuilderOptions<T, string?> MustNotBeFromTheFuture<T>(
        this IRuleBuilder<T, string?> rule, Func<TimeProvider> clock) =>
        rule.Must(id => string.CompareOrdinal(id, LatestAllowedId(clock().GetUtcNow())) <= 0)
            .WithMessage((_, value) => $"{value} is from the future.");

    private static string LatestAllowedId(DateTimeOffset now) =>
        Ulid.NewUlid(now + MaxClockAhead, MaxRandomness).ToString();
}
