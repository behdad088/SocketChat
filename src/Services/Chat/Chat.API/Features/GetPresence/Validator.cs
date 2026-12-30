using FluentValidation;

namespace Chat.Api.Features.GetPresence;

public class Validator : Validator<Request>
{
    public const int MaxUserIds = 100;

    public Validator()
    {
        RuleFor(x => x.UserIds)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(ids => ids!.Count <= MaxUserIds).WithMessage($"At most {MaxUserIds} user ids are allowed.")
            .Must(ids => ids!.Distinct(StringComparer.Ordinal).Count() == ids!.Count)
            .WithMessage("user ids must be unique.");
        RuleForEach(x => x.UserIds)
            .Must(IsUserId)
            .WithMessage((_, value) => $"{value} is not a lowercase UUID.");
    }

    private static bool IsUserId(string? id) =>
        Guid.TryParseExact(id, "D", out var guid) && guid.ToString() == id;
}
