namespace Chat.Api.Redis;

public sealed class PendingCacheUnavailableException(Exception inner)
    : Exception("The pending-message cache is unavailable.", inner);
