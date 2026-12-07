using Microsoft.AspNetCore.Mvc;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers.Api;

[ApiController]
[ProtectedRoute]
public sealed class EnrollmentsApiController : ControllerBase
{
    [Route("api/enrollments/{**path}")]
    public IActionResult Retired() => StatusCode(StatusCodes.Status410Gone,
        new { message = "Sử dụng /api/academic để truy cập ghi danh theo lớp học phần." });
}
