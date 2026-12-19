namespace Chat.Api.Authentication;

public static class ChatPolicies
{
    public const string CanRead = "CanRead";
    public const string CanWrite = "CanWrite";
}

// The values Identity seeds on its admin and customer roles and issues in every access token.
public static class ChatPermissions
{
    public const string ClaimType = "permissions";
    public const string Scope = "chat";
    public const string Read = "chat:user-message:read";
    public const string Write = "chat:user-message:write";
}
