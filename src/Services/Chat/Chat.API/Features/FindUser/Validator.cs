using FluentValidation;

namespace Chat.Api.Features.FindUser;

public class Validator : Validator<Request>
{
    public const int MaxEmailLength = 254;

    public Validator()
    {
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .Must(email => !string.IsNullOrWhiteSpace(email))
            .WithMessage("email is required.")
            .Must(email => email!.Trim().Length <= MaxEmailLength && IsEmailShaped(email.Trim()))
            .WithMessage($"email must be an email address of at most {MaxEmailLength} characters.");
    }

    private static bool IsEmailShaped(string email)
    {
        var at = email.IndexOf('@');
        return at > 0 && at == email.LastIndexOf('@') && at < email.Length - 1;
    }
}
