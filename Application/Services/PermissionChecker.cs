using System.Security.Claims;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public sealed class PermissionChecker(IRoleRepository roleRepository) : IPermissionChecker
{
    private string? _cachedRoleName;
    private AppRole? _cachedRole;

    public async Task<bool> HasPermissionAsync(
        ClaimsPrincipal user,
        string permission,
        CancellationToken cancellationToken = default)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var roleName = user.FindFirstValue(ClaimTypes.Role);
        if (string.IsNullOrWhiteSpace(roleName))
        {
            return false;
        }

        if (!string.Equals(_cachedRoleName, roleName, StringComparison.Ordinal))
        {
            _cachedRoleName = roleName;
            _cachedRole = await roleRepository.GetByNameAsync(roleName, cancellationToken);
        }

        return _cachedRole?.HasPermission(permission) == true;
    }
}
