using FluentValidation;

namespace Chat.Api.Features.Push.DeletePushSubscription;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.Endpoint).MustBePushEndpoint();
    }
}
