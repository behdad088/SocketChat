using Shared;

namespace Chat.Api.Features.StartConversation;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.RecipientId).MustBeValidGuid();
    }
}
