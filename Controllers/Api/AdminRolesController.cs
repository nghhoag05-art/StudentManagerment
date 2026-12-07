using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers.Api;

[ApiController]
[Route("api/admin/roles")]
[ProtectedRoute]
[Authorize(Policy = AppPolicies.ManageUsersAndRoles)]
public sealed class AdminRolesController(IRoleService roleService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await roleService.GetAllAsync(cancellationToken));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
    {
        var role = await roleService.GetByIdAsync(id, cancellationToken);
        return role is null ? NotFound() : Ok(role);
    }

    [HttpPost]
    public async Task<IActionResult> Create(RoleUpsertRequest request, CancellationToken cancellationToken)
    {
        var result = await roleService.CreateAsync(ToForm(request), cancellationToken);
        return ToActionResult(result, created: true);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, RoleUpsertRequest request, CancellationToken cancellationToken)
    {
        var result = await roleService.UpdateAsync(id, ToForm(request), cancellationToken);
        return ToActionResult(result);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await roleService.DeleteAsync(id, cancellationToken);
        return result.Succeeded ? NoContent() : ToFailureResult(result);
    }

    private static RoleForm ToForm(RoleUpsertRequest request) => new()
    {
        Name = request.Name,
        Description = request.Description,
        CanViewStudents = request.CanViewStudents,
        CanManageStudents = request.CanManageStudents,
        CanDeleteStudents = request.CanDeleteStudents,
        CanViewCourses = request.CanViewCourses,
        CanManageCourses = request.CanManageCourses,
        CanViewInstructors = request.CanViewInstructors,
        CanManageInstructors = request.CanManageInstructors,
        CanManageEnrollments = request.CanManageEnrollments,
        CanViewAttendance = request.CanViewAttendance,
        CanManageAttendance = request.CanManageAttendance,
        CanManageUsersAndRoles = request.CanManageUsersAndRoles
    };

    private IActionResult ToActionResult(RoleCommandResult result, bool created = false)
    {
        if (!result.Succeeded)
        {
            return ToFailureResult(result);
        }

        return created
            ? CreatedAtAction(nameof(GetById), new { id = result.Role!.Id }, result.Role)
            : Ok(result.Role);
    }

    private IActionResult ToFailureResult(RoleCommandResult result) => result.FailureReason switch
    {
        RoleCommandFailureReason.NotFound => NotFound(new { message = result.ErrorMessage }),
        RoleCommandFailureReason.AlreadyExists => Conflict(new { message = result.ErrorMessage }),
        _ => BadRequest(new { message = result.ErrorMessage })
    };
}

public sealed class RoleUpsertRequest
{
    [Required, StringLength(50, MinimumLength = 2)]
    public string Name { get; init; } = string.Empty;

    [StringLength(200)]
    public string? Description { get; init; }

    public bool CanViewStudents { get; init; }
    public bool CanManageStudents { get; init; }
    public bool CanDeleteStudents { get; init; }
    public bool CanViewCourses { get; init; } = true;
    public bool CanManageCourses { get; init; }
    public bool CanViewInstructors { get; init; }
    public bool CanManageInstructors { get; init; }
    public bool CanManageEnrollments { get; init; }
    public bool CanViewAttendance { get; init; }
    public bool CanManageAttendance { get; init; }
    public bool CanManageUsersAndRoles { get; init; }
}
