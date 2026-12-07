using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ProtectedRoute]
[Authorize(Policy = AppPolicies.ManageUsersAndRoles)]
public sealed class RolesController(IRoleService roleService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new RolesIndexViewModel
        {
            Roles = await roleService.GetAllAsync(cancellationToken),
            Form = new RoleForm()
        });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(RoleForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(nameof(Index), new RolesIndexViewModel
            {
                Roles = await roleService.GetAllAsync(cancellationToken),
                Form = form
            });
        }

        var result = await roleService.CreateAsync(form, cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(
                result.FailureReason == RoleCommandFailureReason.AlreadyExists ? nameof(RoleForm.Name) : string.Empty,
                result.ErrorMessage ?? "Không thể tạo vai trò.");
            return View(nameof(Index), new RolesIndexViewModel
            {
                Roles = await roleService.GetAllAsync(cancellationToken),
                Form = form
            });
        }

        TempData["Notice"] = $"Đã tạo vai trò {result.Role!.Name}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var role = await roleService.GetByIdAsync(id, cancellationToken);
        if (role is null)
        {
            return NotFound();
        }

        return View(new RoleForm
        {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description,
            IsSystemRole = role.IsSystemRole,
            CanViewStudents = role.CanViewStudents,
            CanManageStudents = role.CanManageStudents,
            CanDeleteStudents = role.CanDeleteStudents,
            CanViewCourses = role.CanViewCourses,
            CanManageCourses = role.CanManageCourses,
            CanViewInstructors = role.CanViewInstructors,
            CanManageInstructors = role.CanManageInstructors,
            CanManageEnrollments = role.CanManageEnrollments,
            CanViewAttendance = role.CanViewAttendance,
            CanManageAttendance = role.CanManageAttendance,
            CanManageUsersAndRoles = role.CanManageUsersAndRoles
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, RoleForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var result = await roleService.UpdateAsync(id, form, cancellationToken);
        if (!result.Succeeded)
        {
            if (result.FailureReason == RoleCommandFailureReason.NotFound)
            {
                return NotFound();
            }

            ModelState.AddModelError(
                result.FailureReason == RoleCommandFailureReason.AlreadyExists ? nameof(RoleForm.Name) : string.Empty,
                result.ErrorMessage ?? "Không thể cập nhật vai trò.");
            return View(form);
        }

        TempData["Notice"] = $"Đã cập nhật vai trò {result.Role!.Name}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await roleService.DeleteAsync(id, cancellationToken);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.ErrorMessage;
        }
        else
        {
            TempData["Notice"] = $"Đã xóa vai trò {result.Role!.Name}.";
        }

        return RedirectToAction(nameof(Index));
    }
}
