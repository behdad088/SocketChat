using Chat.Messaging;
using FluentValidation;

namespace Chat.EventProcessor.Messaging;

public sealed class MessageCreatedEventValidator : AbstractValidator<MessageCreatedEvent>
{
    public MessageCreatedEventValidator()
    {
        RuleFor(e => e.MessageId).NotEmpty();
        RuleFor(e => e.ConversationId).NotEmpty();
        RuleFor(e => e.SenderId).NotEmpty();
        RuleFor(e => e.RecipientId).NotEmpty();
        RuleFor(e => e.Content).NotEmpty();
    }
}
