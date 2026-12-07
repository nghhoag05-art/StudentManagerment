using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Infrastructure.Persistence;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    public DbSet<Student> Students => Set<Student>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Instructor> Instructors => Set<Instructor>();
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<AppRole> Roles => Set<AppRole>();
    public DbSet<EmailVerificationCode> EmailVerificationCodes => Set<EmailVerificationCode>();
    public DbSet<EmailDeliveryLog> EmailDeliveryLogs => Set<EmailDeliveryLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        AcademicModel.Configure(modelBuilder);

        modelBuilder.Entity<Student>(entity =>
        {
            entity.Ignore(student => student.Enrollments);
            entity.ToTable("Students", table => table.HasCheckConstraint(
                "CK_Students_Status", "[Status] IN ('Active', 'Deferred', 'Suspended', 'Graduated', 'Withdrawn')"));
            entity.HasIndex(student => student.StudentCode).IsUnique();
            entity.Property(student => student.Email).UseCollation("NOCASE");
            entity.HasIndex(student => student.Email).IsUnique();
            entity.Property(student => student.Status).HasDefaultValue(StudentStatus.Active);
            entity.HasOne<UserAccount>().WithOne().HasForeignKey<Student>(student => student.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Instructor>(entity =>
        {
            entity.Ignore(instructor => instructor.Courses);
            entity.Property(instructor => instructor.Email).UseCollation("NOCASE");
            entity.HasIndex(instructor => instructor.Email).IsUnique();
            entity.HasIndex(instructor => instructor.InstructorCode).IsUnique();
            entity.HasOne<UserAccount>().WithOne().HasForeignKey<Instructor>(instructor => instructor.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Course>(entity =>
        {
            entity.HasIndex(course => course.CourseCode).IsUnique();
            entity.Ignore(course => course.InstructorId);
            entity.Ignore(course => course.Instructor);
            entity.Ignore(course => course.Enrollments);
        });

        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.Ignore(user => user.IsGmailVerified);
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.Email).IsRequired().HasMaxLength(256).UseCollation("NOCASE");
            entity.Property(user => user.FullName).IsRequired().HasMaxLength(120);
            entity.Property(user => user.PasswordHash).IsRequired();
            entity.Property(user => user.Role).IsRequired().HasMaxLength(50);
            entity.Property(user => user.IsActive).HasDefaultValue(true);
            entity.Property(user => user.TokenVersion).HasDefaultValue(string.Empty);
            entity.Property(user => user.LinkedGmail).HasMaxLength(256).UseCollation("NOCASE");
            entity.HasIndex(user => user.LinkedGmail).IsUnique().HasFilter("[LinkedGmail] IS NOT NULL");
        });

        modelBuilder.Entity<EmailVerificationCode>(entity =>
        {
            entity.ToTable("EmailVerificationCode");
            entity.Property(x => x.TargetGmail).IsRequired().HasMaxLength(256).UseCollation("NOCASE");
            entity.Property(x => x.Purpose).IsRequired().HasMaxLength(32);
            entity.Property(x => x.CodeHash).IsRequired().HasMaxLength(128);
            entity.HasIndex(x => new { x.UserId, x.Purpose, x.CreatedAtUtc });
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmailDeliveryLog>(entity =>
        {
            entity.ToTable("EmailDeliveryLog");
            entity.Property(x => x.RecipientGmail).IsRequired().HasMaxLength(256).UseCollation("NOCASE");
            entity.Property(x => x.Purpose).IsRequired().HasMaxLength(32);
            entity.Property(x => x.Subject).IsRequired().HasMaxLength(200);
            entity.Property(x => x.BodyPreview).IsRequired().HasMaxLength(1000);
            entity.Property(x => x.DeliveryMode).IsRequired().HasMaxLength(32);
            entity.Property(x => x.ErrorMessage).HasMaxLength(500);
            entity.HasIndex(x => x.CreatedAtUtc);
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AppRole>(entity =>
        {
            entity.HasIndex(role => role.Name).IsUnique();
            entity.Property(role => role.Name).IsRequired().HasMaxLength(50);
            entity.Property(role => role.Description).HasMaxLength(200);
        });

        base.OnModelCreating(modelBuilder);
    }
}
