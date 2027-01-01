using Microsoft.AspNetCore.SignalR;

namespace Chat.Api.Hubs;

public static class HubErrors
{
    public const string Invalid = "invalid";
    public const string NotFound = "not_found";
    public const string NotAllowed = "not_allowed";
    public const string Expired = "expired";
    public const string Deleted = "deleted";
    public const string NotSavedYet = "not_saved_yet";
    public const string Conflict = "conflict";
    public const string Unavailable = "unavailable";
    public const string RateLimited = "rate_limited";
    public const string Busy = "busy";

    public static HubException Of(string code) => new(code);
}
