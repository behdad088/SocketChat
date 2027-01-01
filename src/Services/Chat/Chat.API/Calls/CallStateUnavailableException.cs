namespace Chat.Api.Calls;

public sealed class CallStateUnavailableException(Exception inner)
    : Exception("The call state store is unavailable.", inner);
