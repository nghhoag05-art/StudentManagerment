using Microsoft.AspNetCore.Authorization;

namespace StudentManagement.Infrastructure.Auth;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ProtectedRouteAttribute : AuthorizeAttribute
{
}
