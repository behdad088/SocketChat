using Identity.API.Data;
using Microsoft.EntityFrameworkCore;

namespace Identity.API.Endpoints;

public static class UsersSyncEndpoints
{
    public const string SchemeName = "UsersSync";
    public const string PolicyName = "users-sync";
    public const int MaxPageSize = 1000;
    public const int MaxQueryIds = 100;

    public static IEndpointRouteBuilder MapUsersSyncEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/internal/users").RequireAuthorization(PolicyName);

        group.MapGet(string.Empty, ListUsersAsync);

        group.MapPost("/query", QueryUsersAsync)
            .AddEndpointFilter<ValidationFilter<QueryUsersRequest>>();

        return app;
    }

    private static async Task<IResult> ListUsersAsync(
        ApplicationDbContext dbContext,
        string? after,
        int? limit,
        CancellationToken ct)
    {
        var pageSize = Math.Min(limit ?? MaxPageSize, MaxPageSize);
        if (pageSize < 1)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["limit"] = ["The limit must be at least 1."]
            });

        var users = dbContext.Users.AsNoTracking().Where(u => u.Email != null && u.Email != "");
        if (!string.IsNullOrEmpty(after))
            users = users.Where(u => string.Compare(u.Id, after) > 0);

        var page = await users
            .OrderBy(u => u.Id)
            .Take(pageSize)
            .Select(u => new UserVersionResponse(u.Id, u.Version))
            .ToListAsync(ct);

        var next = page.Count == pageSize ? page[^1].Id : null;
        return Results.Ok(new UserVersionPageResponse(page, next));
    }

    private static async Task<IResult> QueryUsersAsync(
        ApplicationDbContext dbContext,
        QueryUsersRequest request,
        CancellationToken ct)
    {
        var users = await dbContext.Users.AsNoTracking()
            .Where(u => request.Ids.Contains(u.Id) && u.Email != null && u.Email != "")
            .Select(u => new SyncUserResponse(
                u.Id, u.Email!, u.UserName!, u.Name, u.LastName, u.ProfilePicture, u.EmailConfirmed, u.Version))
            .ToListAsync(ct);

        return Results.Ok(users);
    }
}
