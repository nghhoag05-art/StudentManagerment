using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DatabaseInitializer));

        await AcademicSchema.UpgradeAsync(db, logger);
        await SqliteWriteTransaction.ExecuteAsync(db, async cancellationToken =>
        {
            await SeedRolesAsync(db);
            await SeedAdminAsync(db, app.Configuration);
            await CampusRichSeedData.BackfillExistingGmailsAsync(db, cancellationToken);

            if (app.Environment.IsDevelopment() && app.Configuration.GetValue("DemoData:Enabled", true))
            {
                await CampusV3UniversitySeed.SeedAsync(db, logger, cancellationToken);
            }

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE SchemaUpgradeVersions SET SeedCompleted = 1
                WHERE Version = {AcademicSchema.Version} AND WasFresh = 1 AND SeedCompleted = 0
                """, cancellationToken);

            return true;
        });
    }


    private static async Task SeedRolesAsync(ApplicationDbContext dbContext)
    {
        var now = DateTime.UtcNow;
        var defaultRoles = new[]
        {
            new AppRole
            {
                Name = UserRoles.Admin,
                Description = "Quản trị toàn hệ thống, tài khoản, phân quyền và ghi danh.",
                IsSystemRole = true,
                CanViewStudents = true,
                CanManageStudents = true,
                CanDeleteStudents = true,
                CanViewCourses = true,
                CanManageCourses = true,
                CanViewInstructors = true,
                CanManageInstructors = true,
                CanManageEnrollments = true,
                CanViewAttendance = true,
                CanManageAttendance = true,
                CanManageUsersAndRoles = true,
                CreatedAtUtc = now
            },
            new AppRole
            {
                Name = UserRoles.Instructor,
                Description = "Giảng viên xem khoa/môn/lớp phụ trách, điểm danh đúng giờ, chấm & công bố điểm và phản hồi học tập.",
                IsSystemRole = true,
                CanViewStudents = true,
                CanManageStudents = false,
                CanDeleteStudents = false,
                CanViewCourses = true,
                CanManageCourses = false,
                CanViewInstructors = false,
                CanManageInstructors = false,
                CanManageEnrollments = false,
                CanViewAttendance = true,
                CanManageAttendance = true,
                CanManageUsersAndRoles = false,
                CreatedAtUtc = now
            },
            new AppRole
            {
                Name = UserRoles.Student,
                Description = "Học viên xem học phần, điểm danh và thông tin cá nhân.",
                IsSystemRole = true,
                CanViewStudents = false,
                CanManageStudents = false,
                CanDeleteStudents = false,
                CanViewCourses = true,
                CanManageCourses = false,
                CanViewInstructors = false,
                CanManageInstructors = false,
                CanManageEnrollments = false,
                CanViewAttendance = true,
                CanManageAttendance = false,
                CanManageUsersAndRoles = false,
                CreatedAtUtc = now
            }
        };

        var existingRoles = await dbContext.Roles.ToListAsync();
        foreach (var role in defaultRoles)
        {
            var existing = existingRoles.FirstOrDefault(item => item.Name.Equals(role.Name, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                dbContext.Roles.Add(role);
            }
            else
            {
                existing.IsSystemRole = true;
                if (existing.Name.Equals(UserRoles.Instructor, StringComparison.OrdinalIgnoreCase))
                {
                    existing.Description = role.Description;
                    existing.CanManageStudents = false;
                    existing.CanViewInstructors = false;
                }
            }
        }

        await dbContext.SaveChangesAsync();
    }

    private static async Task SeedAdminAsync(ApplicationDbContext db, IConfiguration configuration)
    {
        var configuredEmail = configuration["BootstrapAdmin:Email"];
        var configuredPassword = configuration["BootstrapAdmin:Password"];
        var useConfiguredAdmin = !string.IsNullOrWhiteSpace(configuredEmail) && !string.IsNullOrWhiteSpace(configuredPassword);
        var email = useConfiguredAdmin ? configuredEmail!.Trim().ToLowerInvariant() : "admin@gmail.com";
        if (await db.Users.AnyAsync(user => user.Email == email)
            || !useConfiguredAdmin && await db.Users.AnyAsync(user => user.Role == UserRoles.Admin))
        {
            return;
        }

        db.Users.Add(NewUser(email, configuration["BootstrapAdmin:FullName"] ?? "Quản trị viên",
            useConfiguredAdmin ? configuredPassword! : "123456", UserRoles.Admin));
        await db.SaveChangesAsync();
    }

    internal static UserAccount NewUser(string email, string name, string password, string role) => new()
    {
        Email = email,
        FullName = name,
        PasswordHash = PasswordHasher.HashPassword(password),
        Role = role,
        IsActive = true,
        CreatedAtUtc = DateTime.UtcNow
    };
}
