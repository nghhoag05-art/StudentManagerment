using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ApiController]
[Route("api/admin/users")]
[ProtectedRoute]
[Authorize(Policy = AppPolicies.ManageUsersAndRoles)]
public sealed class AdminUsersController(IUserService userService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await userService.GetAllAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> Create(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var result = await userService.CreateAsync(request.Email, request.FullName, request.Password, request.Role, cancellationToken);
        return ToActionResult(result, created: true);
    }

    [HttpPut("{id:int}/role")]
    public async Task<IActionResult> SetRole(int id, UpdateRoleRequest request, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Unauthorized();
        }

        var result = await userService.UpdateRoleAsync(id, request.Role, actingAdminId.Value, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPut("{id:int}/status")]
    public async Task<IActionResult> SetStatus(int id, UpdateStatusRequest request, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Unauthorized();
        }

        var result = await userService.SetActiveStatusAsync(id, request.IsActive, actingAdminId.Value, cancellationToken);
        return ToActionResult(result);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Unauthorized();
        }

        var result = await userService.DeleteAsync(id, actingAdminId.Value, cancellationToken);
        if (!result.Succeeded)
        {
            return ToFailureResult(result);
        }

        return NoContent();
    }

    private IActionResult ToActionResult(UserCommandResult result, bool created = false)
    {
        if (!result.Succeeded)
        {
            return ToFailureResult(result);
        }

        return created
            ? Created($"/api/admin/users/{result.User!.Id}", result.User)
            : Ok(result.User);
    }

    private IActionResult ToFailureResult(UserCommandResult result) => result.FailureReason switch
    {
        UserCommandFailureReason.NotFound => NotFound(new { message = result.ErrorMessage }),
        UserCommandFailureReason.EmailAlreadyExists => Conflict(new { message = result.ErrorMessage }),
        _ => BadRequest(new { message = result.ErrorMessage })
    };
}

public sealed class CreateUserRequest
{
    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; init; } = string.Empty;

    [Required, MinLength(2), MaxLength(120)]
    public string FullName { get; init; } = string.Empty;

    [Required, MinLength(6), MaxLength(128)]
    public string Password { get; init; } = string.Empty;

    [Required]
    public string Role { get; init; } = UserRoles.Student;
}

public sealed class UpdateRoleRequest
{
    [Required]
    public string Role { get; init; } = string.Empty;
}

public sealed class UpdateStatusRequest
{
    public bool IsActive { get; init; }
}
