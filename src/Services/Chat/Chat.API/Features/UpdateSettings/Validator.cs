using FluentValidation;

namespace Chat.Api.Features.UpdateSettings;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.ReadReceipts).NotNull().WithName("read_receipts");
    }
}
