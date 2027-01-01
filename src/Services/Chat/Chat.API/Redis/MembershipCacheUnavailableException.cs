namespace Chat.Api.Redis;

public sealed class MembershipCacheUnavailableException(Exception inner)
    : Exception("The conversation membership cache is unavailable.", inner);
