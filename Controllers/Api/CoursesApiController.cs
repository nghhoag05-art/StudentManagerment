using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers.Api;

[ApiController]
[Route("api/courses")]
[ProtectedRoute]
[Authorize(Policy = AppPolicies.ViewCourses)]
public sealed class CoursesApiController(ICourseService courseService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        IReadOnlyList<Course> courses;
        if (User.HasRole(UserRoles.Student))
        {
            courses = await courseService.GetForStudentAsync(User.GetUserId(), cancellationToken: cancellationToken);
        }
        else if (User.HasRole(UserRoles.Instructor))
        {
            courses = await courseService.GetForInstructorAsync(User.GetUserId(), cancellationToken: cancellationToken);
        }
        else
        {
            courses = await courseService.GetAllAsync(cancellationToken);
        }

        return Ok(courses.Select(ToDto));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
    {
        if (User.HasRole(UserRoles.Student))
        {
            var enrolled = await courseService.GetForStudentAsync(User.GetUserId(), id, cancellationToken);
            return enrolled.Count == 0 ? Forbid() : Ok(ToDto(enrolled[0]));
        }

        if (User.HasRole(UserRoles.Instructor))
        {
            var taught = await courseService.GetForInstructorAsync(User.GetUserId(), id, cancellationToken);
            return taught.Count == 0 ? Forbid() : Ok(ToDto(taught[0]));
        }

        var course = await courseService.GetByIdAsync(id, cancellationToken);
        return course is null ? NotFound() : Ok(ToDto(course));
    }

    [HttpPost]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Create(CourseUpsertRequest request, CancellationToken cancellationToken)
    {
        if (request.InstructorId.HasValue)
        {
            return Conflict(new { message = "Hãy phân công giảng viên cho lớp học phần." });
        }

        var course = request.ToCourse();
        try
        {
            await courseService.CreateAsync(course, cancellationToken);
        }
        catch (CourseConflictException exception)
        {
            return Conflict(new { message = exception.Message });
        }

        return CreatedAtAction(nameof(GetById), new { id = course.Id }, ToDto(course));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Update(int id, CourseUpsertRequest request, CancellationToken cancellationToken)
    {
        if (request.InstructorId.HasValue)
        {
            return Conflict(new { message = "Hãy phân công giảng viên cho lớp học phần." });
        }

        var course = request.ToCourse();
        course.Id = id;
        try
        {
            var updated = await courseService.UpdateAsync(id, course, cancellationToken);
            return updated ? Ok(ToDto(course)) : NotFound();
        }
        catch (CourseConflictException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        try
        {
            var deleted = await courseService.DeleteAsync(id, cancellationToken);
            return deleted ? NoContent() : NotFound();
        }
        catch (CourseConflictException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    private static CourseDto ToDto(Course course) =>
        new(course.Id, course.CourseCode, course.Name, course.Credits, course.Description, null, null);
}

public sealed record CourseDto(
    int Id,
    string CourseCode,
    string Name,
    int Credits,
    string? Description,
    int? InstructorId,
    string? InstructorName);

public sealed class CourseUpsertRequest
{
    [Required, StringLength(20)]
    public string CourseCode { get; init; } = string.Empty;

    [Required, StringLength(120)]
    public string Name { get; init; } = string.Empty;

    [Range(1, 12)]
    public int Credits { get; init; } = 3;

    [StringLength(500)]
    public string? Description { get; init; }

    public int? InstructorId { get; init; }

    internal Course ToCourse() => new()
    {
        CourseCode = CourseCode,
        Name = Name,
        Credits = Credits,
        Description = Description
    };
}
