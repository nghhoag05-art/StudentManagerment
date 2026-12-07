using Microsoft.AspNetCore.Mvc;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ProtectedRoute]
public sealed class AttendanceController : Controller
{
    [HttpGet]
    public IActionResult Index(int? courseId, DateOnly? date) =>
        RedirectToAction(nameof(AcademicController.Index), "Academic", new { course = courseId, week = date });

    [HttpGet]
    public IActionResult My() => RedirectToAction(nameof(AcademicController.Index), "Academic");
}
