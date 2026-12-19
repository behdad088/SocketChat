using System.Security.Claims;

namespace Chat.Api.Authentication;

public static class ClaimsPrincipalExtensions
{
    public static string UserId(this ClaimsPrincipal user) =>
        user.FindFirst("sub")?.Value
        ?? throw new InvalidOperationException("The authenticated user has no 'sub' claim.");
}
