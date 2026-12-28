using FluentValidation;
using Shared;

namespace Chat.Api.Features.MarkChannelRead;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.PeerUserId).MustBeValidGuid();
        RuleFor(x => x.MessageId)
            .MustBeUppercaseUlid()
            .DependentRules(() => RuleFor(x => x.MessageId)
                .MustNotBeFromTheFuture(Resolve<TimeProvider>)
                .WithMessage("message_id is from the future."));
    }
}
