using FluentValidation;

namespace Chat.Api.Features.Push.SavePushSubscription;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.Endpoint).MustBePushEndpoint();
        RuleFor(x => x.Keys).NotNull().WithName("keys");
        RuleFor(x => x.Keys!.P256dh).MustBeBase64UrlKey().WithName("keys.p256dh").When(x => x.Keys is not null);
        RuleFor(x => x.Keys!.Auth).MustBeBase64UrlKey().WithName("keys.auth").When(x => x.Keys is not null);
    }
}
