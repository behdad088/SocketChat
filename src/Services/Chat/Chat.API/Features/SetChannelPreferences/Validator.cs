using FluentValidation;
using Shared;

namespace Chat.Api.Features.SetChannelPreferences;

public class Validator : Validator<Request>
{
    public Validator()
    {
        RuleFor(x => x.PeerUserId).MustBeValidGuid();
        RuleFor(x => x)
            .Must(x => x.State is not null || x.IsPinned is not null)
            .WithName("body")
            .WithMessage("Send state, is_pinned or both.");
        RuleFor(x => x.State)
            .Must(state => ChannelStates.TryParse(state, out _))
            .When(x => x.State is not null)
            .WithMessage("state must be active, muted or archived.");
    }
}
