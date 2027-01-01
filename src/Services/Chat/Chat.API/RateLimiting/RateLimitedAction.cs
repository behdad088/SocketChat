namespace Chat.Api.RateLimiting;

public enum RateLimitedAction
{
    Send,
    Edit,
    Lookup,
    NewChat,
    Request,
    Typing,
    Call,
    CallSignal
}
