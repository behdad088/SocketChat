using System.Globalization;
using Chat.Api.Features;
using FluentValidation;

namespace Chat.Api.Hubs;

public sealed record SendMessageRequest(string ConversationId, string Content, string? RepliedTo, string CorrelationId);

public sealed record SendMessageResult(string MessageId, DateTimeOffset CreatedAt);

public sealed record EditMessageRequest(string ConversationId, string MessageId, string Content);

public sealed record DeleteMessageRequest(string ConversationId, string MessageId);

public sealed record SetReactionRequest(string ConversationId, string MessageId, string Emoji);

public sealed record RemoveReactionRequest(string ConversationId, string MessageId);

public sealed record TypingRequest(string ConversationId, bool IsTyping);

public static class ChatHubValidation
{
    public const int MaxContentLength = 4000;
    public const int MaxEmojiLength = 32;

    public static IRuleBuilderOptions<T, string?> MustBeMessageContent<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(content => !string.IsNullOrWhiteSpace(content)
                             && content.Length <= MaxContentLength
                             && !content.Contains('\0'))
            .WithMessage($"Content must not be blank, hold a NUL character or exceed {MaxContentLength} characters.");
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

public sealed class EditMessageRequestValidator : AbstractValidator<EditMessageRequest>
{
    public EditMessageRequestValidator()
    {
        RuleFor(request => request.ConversationId).MustBeUppercaseUlid();
        RuleFor(request => request.MessageId).MustBeUppercaseUlid();
        RuleFor(request => request.Content).MustBeMessageContent();
    }
}

public sealed class DeleteMessageRequestValidator : AbstractValidator<DeleteMessageRequest>
{
    public DeleteMessageRequestValidator()
    {
        RuleFor(request => request.ConversationId).MustBeUppercaseUlid();
        RuleFor(request => request.MessageId).MustBeUppercaseUlid();
    }
}

public sealed class SetReactionRequestValidator : AbstractValidator<SetReactionRequest>
{
    public SetReactionRequestValidator()
    {
        RuleFor(request => request.ConversationId).MustBeUppercaseUlid();
        RuleFor(request => request.MessageId).MustBeUppercaseUlid();
        RuleFor(request => request.Emoji)
            .Must(emoji => emoji is not null
                           && emoji.Length <= ChatHubValidation.MaxEmojiLength
                           && new StringInfo(emoji).LengthInTextElements == 1)
            .WithMessage(
                $"Emoji must be exactly one character of at most {ChatHubValidation.MaxEmojiLength} UTF-16 code units.");
    }
}

public sealed class RemoveReactionRequestValidator : AbstractValidator<RemoveReactionRequest>
{
    public RemoveReactionRequestValidator()
    {
        RuleFor(request => request.ConversationId).MustBeUppercaseUlid();
        RuleFor(request => request.MessageId).MustBeUppercaseUlid();
    }
}

public sealed class TypingRequestValidator : AbstractValidator<TypingRequest>
{
    public TypingRequestValidator()
    {
        RuleFor(request => request.ConversationId).MustBeUppercaseUlid();
    }
}
