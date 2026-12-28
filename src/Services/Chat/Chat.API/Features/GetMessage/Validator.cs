namespace Chat.Api.Features.GetMessage;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.MessageId).MustBeUppercaseUlid();
    }
}
