using Chat.Messaging;
using Chat.Storage.Documents;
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
        // Postgres rejects a NUL character in jsonb, so the save could never succeed.
        RuleFor(e => e.Content).Must(content => !content.Contains('\0'));
        RuleFor(e => e.Kind).Must(kind => kind is null or MessageKinds.Call);

        When(e => e.Kind is null, () =>
        {
            RuleFor(e => e.Content).NotEmpty();
            RuleFor(e => e.Call).Null();
        });

        When(e => e.Kind == MessageKinds.Call, () =>
        {
            RuleFor(e => e.Content).Equal("");
            RuleFor(e => e.RepliedTo).Null();
            RuleFor(e => e.Call).NotNull();
            RuleFor(e => e.Call!.CallId).NotEmpty().When(e => e.Call is not null);
            RuleFor(e => e.Call!.Outcome).Must(CallOutcomes.All.Contains).When(e => e.Call is not null);
            RuleFor(e => e.Call!.DurationSeconds).GreaterThanOrEqualTo(0).When(e => e.Call is not null);
            RuleFor(e => e.Call!.DurationSeconds).NotNull().When(e => e.Call?.Outcome == CallOutcomes.Completed);
            RuleFor(e => e.Call!.DurationSeconds).Null()
                .When(e => e.Call is not null && e.Call.Outcome != CallOutcomes.Completed);
        });
    }
}
