using System.Text;
using Chat.Api.Features;
using FluentValidation;

namespace Chat.Api.Hubs;

public sealed record StartCallRequest(string ConversationId);

public sealed record StartCallResult(string CallId, bool CalleeReachable);

public sealed record CallRequest(string CallId);

public sealed record CallSignalRequest(string CallId, string Type, string Payload)
{
    public const int MaxPayloadBytes = 16 * 1024;
}

public sealed record CallConnectedRequest(string CallId, bool Relayed);

public static class CallSignalTypes
{
    public const string Offer = "offer";
    public const string Answer = "answer";
    public const string Candidate = "candidate";

    public static readonly IReadOnlySet<string> All = new HashSet<string> { Offer, Answer, Candidate };
}

public sealed record IncomingCallNotification(string CallId, string ConversationId, string CallerId);

public sealed record CallAcceptedNotification(string CallId);

public sealed record CallSignalNotification(string CallId, string Type, string Payload);

public sealed record CallUpdatedNotification(string CallId, string State);

public sealed record CallEndedNotification(string CallId, string Outcome, int? DurationSeconds);

public sealed class StartCallRequestValidator : AbstractValidator<StartCallRequest>
{
    public StartCallRequestValidator() => RuleFor(request => request.ConversationId).MustBeUppercaseUlid();
}

public sealed class CallRequestValidator : AbstractValidator<CallRequest>
{
    public CallRequestValidator() => RuleFor(request => request.CallId).MustBeUppercaseUlid();
}

public sealed class CallSignalRequestValidator : AbstractValidator<CallSignalRequest>
{
    public CallSignalRequestValidator()
    {
        RuleFor(request => request.CallId).MustBeUppercaseUlid();
        RuleFor(request => request.Type).Must(type => type is not null && CallSignalTypes.All.Contains(type));
        RuleFor(request => request.Payload).Must(payload =>
            payload is not null && Encoding.UTF8.GetByteCount(payload) <= CallSignalRequest.MaxPayloadBytes);
    }
}

public sealed class CallConnectedRequestValidator : AbstractValidator<CallConnectedRequest>
{
    public CallConnectedRequestValidator() => RuleFor(request => request.CallId).MustBeUppercaseUlid();
}
