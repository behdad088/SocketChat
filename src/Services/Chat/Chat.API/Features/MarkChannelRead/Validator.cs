using FluentValidation;
using Shared;

namespace Chat.Api.Features.MarkChannelRead;

public class Validator : Validator<Request>
{
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(1);

    private static readonly byte[] MaxRandomness = Enumerable.Repeat(byte.MaxValue, 10).ToArray();

    // The largest ULID of the last allowed millisecond. Compared as strings, because Ulid.Time throws for
    // timestamps past year 9999, which a valid 26-character ULID can still encode.
    private static string LatestAllowedId(DateTimeOffset now) =>
        Ulid.NewUlid(now + MaxClockAhead, MaxRandomness).ToString();

    public Validator()
    {
        RuleFor(x => x.PeerUserId).MustBeValidGuid();
        RuleFor(x => x.MessageId)
            .MustBeUppercaseUlid()
            .DependentRules(() => RuleFor(x => x.MessageId)
                .Must(id => string.CompareOrdinal(id, LatestAllowedId(Resolve<TimeProvider>().GetUtcNow())) <= 0)
                .WithMessage("message_id is from the future."));
    }
}
