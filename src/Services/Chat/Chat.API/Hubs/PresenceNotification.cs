namespace Chat.Api.Hubs;

public sealed record PresenceNotification(string UserId, bool IsOnline, DateTimeOffset? LastOnline);
