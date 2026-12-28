using FluentValidation;
using Shared;

namespace Chat.Api.Features.MarkChannelRead;

public class Validator : Validator<Request>
{
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(1);

    public Validator()
    {
        RuleFor(x => x.PeerUserId).MustBeValidGuid();
        RuleFor(x => x.MessageId)
            .MustBeUppercaseUlid()
            .DependentRules(() => RuleFor(x => x.MessageId)
                .Must(id => Ulid.Parse(id).Time <= Resolve<TimeProvider>().GetUtcNow() + MaxClockAhead)
                .WithMessage("message_id is from the future."));
    }
}
