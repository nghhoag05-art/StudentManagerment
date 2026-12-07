using System.Security.Claims;

namespace StudentManagement.Controllers;

internal static class ClaimsPrincipalExtensions
{
    public static int? GetUserId(this ClaimsPrincipal principal)
    {
        var raw = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out var id) ? id : null;
    }

    public static string? GetEmail(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimTypes.Email);

    public static bool HasRole(this ClaimsPrincipal principal, string role) =>
        string.Equals(principal.FindFirstValue(ClaimTypes.Role), role, StringComparison.OrdinalIgnoreCase);
}
