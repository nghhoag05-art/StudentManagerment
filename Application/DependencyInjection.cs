using Microsoft.Extensions.DependencyInjection;
using StudentManagement.Application.Services;

namespace StudentManagement.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<IStudentService, StudentService>();
        services.AddScoped<ICourseService, CourseService>();
        services.AddScoped<IInstructorService, InstructorService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<IGmailAccountService, GmailAccountService>();
        services.AddScoped<IGmailNotificationService, GmailNotificationService>();
        services.AddScoped<AcademicProgressionService>();
        services.AddScoped<AcademicPortalService>();
        services.AddScoped<AcademicProfileQueries>();
        services.AddScoped<IPermissionChecker, PermissionChecker>();
        return services;
    }
}
