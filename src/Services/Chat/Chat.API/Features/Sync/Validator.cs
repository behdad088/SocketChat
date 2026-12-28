using FluentValidation;

namespace Chat.Api.Features.Sync;

public class Validator : Validator<Request>
{
    public const int MaxConversations = 100;

    public Validator()
    {
        RuleFor(x => x.Conversations)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(conversations => conversations!.Count is >= 1 and <= MaxConversations)
            .WithMessage($"Between 1 and {MaxConversations} conversations are required.")
            .Must(conversations => conversations!.Select(c => c?.ConversationId).Distinct().Count() == conversations!.Count)
            .WithMessage("Conversation ids must be distinct.");

        RuleForEach(x => x.Conversations).NotNull().ChildRules(checkpoint =>
        {
            checkpoint.RuleFor(c => c.ConversationId).MustBeUppercaseUlid();
            checkpoint.RuleFor(c => c.LastSeenId)
                .Cascade(CascadeMode.Stop)
                .MustBeUppercaseUlid()
                .MustNotBeFromTheFuture(Resolve<TimeProvider>);
            checkpoint.RuleFor(c => c.LastSeenRevisionId)
                .Cascade(CascadeMode.Stop)
                .MustBeUppercaseUlid()
                .MustNotBeFromTheFuture(Resolve<TimeProvider>)
                .When(c => c.LastSeenRevisionId is not null);
        });
    }
}
