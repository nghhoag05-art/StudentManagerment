using Microsoft.AspNetCore.Mvc;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ProtectedRoute]
public sealed class EnrollmentsController : Controller
{
    [HttpGet]
    public IActionResult Index(int? courseId, int? studentId) =>
        RedirectToAction(nameof(AcademicController.Index), "Academic", new { course = courseId, student = studentId });
}
