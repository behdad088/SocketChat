using Chat.Messaging;
using FluentValidation;

namespace Chat.Api.Messaging;

public sealed class MessageProcessedEventValidator : AbstractValidator<MessageProcessedEvent>
{
    public MessageProcessedEventValidator()
    {
        RuleFor(e => e.MessageId).NotEmpty();
        RuleFor(e => e.ConversationId).NotEmpty();
        RuleFor(e => e.SenderId).NotEmpty();
        RuleFor(e => e.Status)
            .Must(status => status is MessageProcessedStatus.Persisted or MessageProcessedStatus.Rejected)
            .WithMessage("'{PropertyName}' must be persisted or rejected.");

        When(e => e.Status == MessageProcessedStatus.Persisted, () =>
        {
            RuleFor(e => e.RecipientId).NotEmpty();
            RuleFor(e => e.Reason).Null();
        });

        When(e => e.Status == MessageProcessedStatus.Rejected, () =>
            RuleFor(e => e.Reason)
                .Must(reason => reason is MessageRejectionReason.NotFound or MessageRejectionReason.NotAllowed)
                .WithMessage("'{PropertyName}' must be not_found or not_allowed."));
    }
}
