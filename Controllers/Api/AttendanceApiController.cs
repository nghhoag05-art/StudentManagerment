using Microsoft.AspNetCore.Mvc;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers.Api;

[ApiController]
[ProtectedRoute]
public sealed class AttendanceApiController : ControllerBase
{
    [Route("api/attendance/{**path}")]
    public IActionResult Retired() => StatusCode(StatusCodes.Status410Gone,
        new { message = "Sử dụng /api/academic để truy cập điểm danh theo lớp học phần." });
}
