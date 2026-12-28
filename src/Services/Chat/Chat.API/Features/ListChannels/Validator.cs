using FluentValidation;

namespace Chat.Api.Features.ListChannels;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 50);
        RuleFor(x => x.Cursor)
            .Must(cursor => ChannelCursor.TryDecode(cursor, out _))
            .When(x => x.Cursor is not null)
            .WithMessage("cursor is not valid.");
    }
}
