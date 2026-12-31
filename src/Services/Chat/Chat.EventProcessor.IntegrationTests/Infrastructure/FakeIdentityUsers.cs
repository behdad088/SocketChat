using System.Collections.Concurrent;
using Chat.EventProcessor.ProfileSync;

namespace Chat.EventProcessor.IntegrationTests.Infrastructure;

public sealed class FakeIdentityUsers : IIdentityUsers
{
    private readonly ConcurrentDictionary<string, IdentityUserRecord> _users = new();
    private readonly ConcurrentDictionary<string, byte> _hiddenFromQuery = new();
    private int _pagesServed;

    public int PageSize { get; set; } = 1000;

    public int? FailOnPage { get; set; }

    public Func<Task>? OnListStarted { get; set; }

    public ConcurrentBag<string> QueriedIds { get; } = [];

    public void Add(IdentityUserRecord user) => _users[user.Id] = user;

    public void HideFromQuery(string id) => _hiddenFromQuery[id] = 0;

    public void Reset()
    {
        _users.Clear();
        _hiddenFromQuery.Clear();
        QueriedIds.Clear();
        PageSize = 1000;
        FailOnPage = null;
        OnListStarted = null;
    }

    public async Task<IdentityUserPage> ListAsync(string? after, CancellationToken ct)
    {
        if (after is null)
        {
            _pagesServed = 0;
            if (OnListStarted is not null)
                await OnListStarted();
        }

        if (++_pagesServed == FailOnPage)
            throw new HttpRequestException("Identity is unavailable.");

        var page = _users.Keys
            .Order(StringComparer.Ordinal)
            .Where(id => after is null || string.CompareOrdinal(id, after) > 0)
            .Take(PageSize)
            .Select(id => new IdentityUserVersion(id, _users[id].Version))
            .ToList();

        return new IdentityUserPage(page, page.Count == PageSize ? page[^1].Id : null);
    }

    public Task<IReadOnlyList<IdentityUserRecord>> QueryAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        foreach (var id in ids)
            QueriedIds.Add(id);

        IReadOnlyList<IdentityUserRecord> found = ids
            .Where(id => !_hiddenFromQuery.ContainsKey(id) && _users.ContainsKey(id))
            .Select(id => _users[id])
            .ToList();
        return Task.FromResult(found);
    }
}
