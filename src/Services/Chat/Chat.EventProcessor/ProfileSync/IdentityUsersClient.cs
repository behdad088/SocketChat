namespace Chat.EventProcessor.ProfileSync;

public sealed class IdentityUsersClient(HttpClient http) : IIdentityUsers
{
    public async Task<IdentityUserPage> ListAsync(string? after, CancellationToken ct)
    {
        var url = after is null ? "api/internal/users" : $"api/internal/users?after={Uri.EscapeDataString(after)}";
        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<IdentityUserPage>(ct)
               ?? throw new HttpRequestException("Identity returned an empty user page.");
    }

    public async Task<IReadOnlyList<IdentityUserRecord>> QueryAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("api/internal/users/query", new { ids }, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<IdentityUserRecord>>(ct) ?? [];
    }
}
