using Chat.Storage.Documents;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features;

// Receipts are reciprocal: a read position is shown only while both people have them on.
public static class ReadReceipts
{
    public static bool IsOn(UserSettingsDocument? settings) => settings?.ReadReceipts ?? true;

    public static string? VisiblePosition(string? peerLastRead, bool callerOn, bool peerOn) =>
        callerOn && peerOn ? peerLastRead : null;

    public static async Task<PeerReceipts> LoadAsync(
        IQuerySession session,
        GetUserSettings getUserSettings,
        string callerId,
        IReadOnlyCollection<string> peerIds,
        CancellationToken ct)
    {
        var peers = peerIds.Distinct().ToList();
        var settings = await getUserSettings(session, new GetUserSettingsParameters([callerId, ..peers]), ct);
        var peerRows = peers.Count == 0
            ? []
            : await session.LoadManyAsync<UserChannelDocument>(
                ct, peers.Select(peer => UserChannelDocument.CreateId(peer, callerId)).ToArray());
        return new PeerReceipts(
            IsOn(settings.GetValueOrDefault(callerId)),
            peers.ToDictionary(peer => peer, peer => IsOn(settings.GetValueOrDefault(peer))),
            peerRows.ToDictionary(row => row.UserId, row => row.LastReadMessageId));
    }
}

public sealed record PeerReceipts(
    bool CallerOn,
    IReadOnlyDictionary<string, bool> PeerOn,
    IReadOnlyDictionary<string, string?> PeerLastRead)
{
    public bool BothOn(string peerId) => CallerOn && PeerOn.GetValueOrDefault(peerId, true);

    public string? VisiblePosition(string peerId) => ReadReceipts.VisiblePosition(
        PeerLastRead.GetValueOrDefault(peerId), CallerOn, PeerOn.GetValueOrDefault(peerId, true));
}
