using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application;
using StudentManagement.Application.Csv;
using StudentManagement.Application.Repositories;
using StudentManagement.Application.Services;
using StudentManagement.Infrastructure.Auth;
using StudentManagement.Infrastructure.Csv;
using StudentManagement.Infrastructure.Email;
using StudentManagement.Infrastructure.Persistence;
using StudentManagement.Infrastructure.Repositories;

namespace StudentManagement.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddStudentManagement(
        this IServiceCollection services,
        IConfiguration configuration,
        string? contentRootPath = null)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("The DefaultConnection connection string is missing.");

        var sqliteBuilder = new SqliteConnectionStringBuilder(connectionString);
        sqliteBuilder.ForeignKeys = true;
        sqliteBuilder.DefaultTimeout = 5;
        if (!string.IsNullOrWhiteSpace(sqliteBuilder.DataSource) &&
            !sqliteBuilder.DataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase) &&
            !Path.IsPathRooted(sqliteBuilder.DataSource) &&
            !string.IsNullOrWhiteSpace(contentRootPath))
        {
            sqliteBuilder.DataSource = Path.Combine(contentRootPath, sqliteBuilder.DataSource);
        }

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<GmailSmtpOptions>(configuration.GetSection(GmailSmtpOptions.SectionName));
        services.AddDataProtection();
        services.AddSingleton<SqliteConnectionSettings>();
        services.AddDbContext<ApplicationDbContext>((provider, options) => options
            .UseSqlite(sqliteBuilder.ToString())
            .AddInterceptors(provider.GetRequiredService<SqliteConnectionSettings>()));

        services.AddScoped<IStudentRepository, StudentRepository>();
        services.AddScoped<ICourseRepository, CourseRepository>();
        services.AddScoped<IInstructorRepository, InstructorRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IGmailEmailSender, GmailEmailSender>();

        services.AddSingleton<ICsvStreamEngine, CsvStreamEngine>();
        services.AddSingleton<ICsvRecordMapper<StudentCsvRecord>, StudentCsvMapper>();
        services.AddSingleton<ICsvRecordMapper<CourseCsvRecord>, CourseCsvMapper>();
        services.AddSingleton<ICsvRecordMapper<GradeCsvRecord>, GradeCsvMapper>();
        services.AddScoped<ICsvDatasetStrategy, StudentCsvDatasetStrategy>();
        services.AddScoped<ICsvDatasetStrategy, CourseCsvDatasetStrategy>();
        services.AddScoped<ICsvDatasetStrategy, GradeCsvDatasetStrategy>();
        services.AddScoped<ICsvDatasetStrategyFactory, CsvDatasetStrategyFactory>();

        services.AddApplicationServices();
        return services;
    }
}
