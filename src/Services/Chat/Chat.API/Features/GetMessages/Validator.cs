using FluentValidation;

namespace Chat.Api.Features.GetMessages;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.ConversationId).MustBeUppercaseUlid();
        RuleFor(x => x.Before).MustBeUppercaseUlid().When(x => x.Before is not null);
        RuleFor(x => x.Limit).InclusiveBetween(1, 100);
    }
}
