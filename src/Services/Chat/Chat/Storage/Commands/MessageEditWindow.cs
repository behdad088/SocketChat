namespace Chat.Storage.Commands;

public static class MessageEditWindow
{
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(15);

    public static bool IsOpen(DateTimeOffset createdAt, DateTimeOffset at) => at - createdAt <= Duration;
}
