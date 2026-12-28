using Chat.Api.Features;
using FluentValidation;

namespace Chat.Api.Hubs;

public sealed record SendMessageRequest(string ConversationId, string Content, string? RepliedTo, string CorrelationId);

public sealed record SendMessageResult(string MessageId, DateTimeOffset CreatedAt);

public static class ChatHubValidation
{
    public const int MaxContentLength = 4000;

    public static IRuleBuilderOptions<T, string?> MustBeMessageContent<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(content => !string.IsNullOrWhiteSpace(content) && content.Length <= MaxContentLength)
            .WithMessage($"Content must not be blank and at most {MaxContentLength} characters.");
}

public sealed class SendMessageRequestValidator : AbstractValidator<SendMessageRequest>
{
    public SendMessageRequestValidator()
    {
        RuleFor(request => request.ConversationId).MustBeUppercaseUlid();
        RuleFor(request => request.Content).MustBeMessageContent();
        RuleFor(request => request.RepliedTo).MustBeUppercaseUlid().When(request => request.RepliedTo is not null);
        RuleFor(request => request.CorrelationId).NotNull().Matches("^[A-Za-z0-9_-]{1,64}$");
    }
}
