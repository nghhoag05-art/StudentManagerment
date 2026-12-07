using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers.Api;

[ApiController]
[Route("api/instructors")]
[ProtectedRoute]
[Authorize(Policy = AppPolicies.ViewInstructors)]
public sealed class InstructorsApiController(IInstructorService instructorService, ProfileProvisioner provisioner) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var instructors = await instructorService.GetAllAsync(cancellationToken);
        return Ok(instructors.Select(ToDto));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
    {
        var instructor = await instructorService.GetByIdAsync(id, cancellationToken);
        return instructor is null ? NotFound() : Ok(ToDto(instructor));
    }

    [HttpPost]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Create(InstructorUpsertRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        if (!await instructorService.IsEmailAvailableAsync(email, cancellationToken: cancellationToken))
        {
            return Conflict(new { message = "Email giảng viên đã tồn tại." });
        }

        var instructor = new Instructor
        {
            FullName = request.FullName.Trim(),
            Email = email,
            Department = request.Department.Trim()
        };

        var error = await provisioner.Create(instructor, request.InitialPassword, cancellationToken);
        if(error!=null) return BadRequest(new{message=error});
        return CreatedAtAction(nameof(GetById), new { id = instructor.Id }, ToDto(instructor));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Update(int id, InstructorUpsertRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        if (!await instructorService.IsEmailAvailableAsync(email, id, cancellationToken))
        {
            return Conflict(new { message = "Email giảng viên đã tồn tại." });
        }

        var updated = await instructorService.UpdateAsync(id, new Instructor
        {
            FullName = request.FullName.Trim(),
            Email = email,
            Department = request.Department.Trim()
        }, cancellationToken);

        if (!updated)
        {
            return NotFound();
        }

        var instructor = await instructorService.GetByIdAsync(id, cancellationToken);
        return instructor is null ? NotFound() : Ok(ToDto(instructor));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await instructorService.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    private static InstructorDto ToDto(Instructor instructor) =>
        new(instructor.Id, instructor.FullName, instructor.Email, instructor.Department);
}

public sealed record InstructorDto(
    int Id,
    string FullName,
    string Email,
    string Department);

public sealed class InstructorUpsertRequest
{
    public string? InitialPassword {get;init;}
    [Required, StringLength(120)]
    public string FullName { get; init; } = string.Empty;

    [Required, EmailAddress, StringLength(160)]
    public string Email { get; init; } = string.Empty;

    [Required, StringLength(100)]
    public string Department { get; init; } = string.Empty;
}
