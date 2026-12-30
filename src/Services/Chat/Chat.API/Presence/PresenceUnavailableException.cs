namespace Chat.Api.Presence;

public sealed class PresenceUnavailableException(Exception inner)
    : Exception("The presence store is unavailable.", inner);
