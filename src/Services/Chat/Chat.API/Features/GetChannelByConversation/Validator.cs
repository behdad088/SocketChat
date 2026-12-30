using FluentValidation;

namespace Chat.Api.Features.GetChannelByConversation;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.ConversationId).MustBeUppercaseUlid();
    }
}
