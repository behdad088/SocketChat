using Chat.Storage.Documents;

namespace Chat.Api.Features;

public static class ChannelStates
{
    private const string Active = "active";
    private const string Muted = "muted";
    private const string Archived = "archived";

    public static string ToName(ChannelState? state) => state switch
    {
        ChannelState.Muted => Muted,
        ChannelState.Archived => Archived,
        _ => Active
    };

    public static bool TryParse(string? name, out ChannelState state)
    {
        (var parsed, state) = name switch
        {
            Active => (true, ChannelState.Active),
            Muted => (true, ChannelState.Muted),
            Archived => (true, ChannelState.Archived),
            _ => (false, default)
        };
        return parsed;
    }

    public static bool IsUppercaseUlid(string? value) =>
        Ulid.TryParse(value, out var ulid) && ulid.ToString() == value;
}
