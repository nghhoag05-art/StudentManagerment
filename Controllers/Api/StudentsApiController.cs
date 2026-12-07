using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers.Api;

[ApiController]
[Route("api/students")]
[ProtectedRoute]
public sealed class StudentsApiController(IStudentService studentService, ProfileProvisioner provisioner) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AppPolicies.ViewStudents)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var students = await studentService.GetAllAsync(cancellationToken);
        return Ok(students.Select(ToDto));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = AppPolicies.ViewStudents)]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
    {
        var student = await studentService.GetByIdAsync(id, cancellationToken);
        return student is null ? NotFound() : Ok(ToDto(student));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
    {
        var email = User.GetEmail();
        if (string.IsNullOrWhiteSpace(email))
        {
            return Unauthorized();
        }

        var student = await studentService.GetByEmailAsync(email, cancellationToken);
        return student is null
            ? NotFound(new { message = "Chưa có hồ sơ sinh viên gắn với email này." })
            : Ok(ToDto(student));
    }

    [HttpPost]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> Create(StudentUpsertRequest request, CancellationToken cancellationToken)
    {
        var studentCode = request.StudentCode.Trim();
        var existingByEmail = await studentService.GetByEmailAsync(request.Email, cancellationToken);
        if (existingByEmail is not null && existingByEmail.UserId.HasValue)
        {
            return Conflict(new { message = "Email đã được dùng cho một hồ sơ sinh viên đã có tài khoản." });
        }

        if (existingByEmail is null && !await studentService.IsStudentCodeAvailableAsync(studentCode, cancellationToken: cancellationToken))
        {
            return Conflict(new { message = "Mã sinh viên đã tồn tại." });
        }

        var student = new Student
        {
            StudentCode = studentCode,
            FullName = request.FullName.Trim(),
            Email = request.Email.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            EnrolledOn = request.EnrolledOn ?? DateTime.Today
        };

        var error = await provisioner.Create(student, request.InitialPassword, cancellationToken);
        if(error!=null) return BadRequest(new{message=error});
        return CreatedAtAction(nameof(GetById), new { id = student.Id }, ToDto(student));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> Update(int id, StudentUpsertRequest request, CancellationToken cancellationToken)
    {
        var studentCode = request.StudentCode.Trim();
        if (!await studentService.IsStudentCodeAvailableAsync(studentCode, id, cancellationToken))
        {
            return Conflict(new { message = "Mã sinh viên đã tồn tại." });
        }

        if (!await studentService.IsStudentEmailAvailableAsync(request.Email, id, cancellationToken))
        {
            return Conflict(new { message = "Email đã được dùng cho một hồ sơ sinh viên." });
        }

        var updated = await studentService.UpdateAsync(id, new Student
        {
            StudentCode = studentCode,
            FullName = request.FullName.Trim(),
            Email = request.Email.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            EnrolledOn = request.EnrolledOn ?? DateTime.Today
        }, cancellationToken);

        if (!updated)
        {
            return NotFound();
        }

        var student = await studentService.GetByIdAsync(id, cancellationToken);
        return student is null ? NotFound() : Ok(ToDto(student));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = AppPolicies.DeleteStudents)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await studentService.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    private static StudentDto ToDto(Student student) =>
        new(student.Id, student.StudentCode, student.FullName, student.Email, student.PhoneNumber, student.EnrolledOn);
}

public sealed record StudentDto(
    int Id,
    string StudentCode,
    string FullName,
    string Email,
    string? PhoneNumber,
    DateTime EnrolledOn);

public sealed class StudentUpsertRequest
{
    public string? InitialPassword {get;init;}
    [Required, StringLength(20)]
    public string StudentCode { get; init; } = string.Empty;

    [Required, StringLength(120)]
    public string FullName { get; init; } = string.Empty;

    [Required, EmailAddress, StringLength(160)]
    public string Email { get; init; } = string.Empty;

    [StringLength(30)]
    public string? PhoneNumber { get; init; }

    public DateTime? EnrolledOn { get; init; }
}
