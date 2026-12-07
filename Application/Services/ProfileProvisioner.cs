using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Application.Services;

public sealed class ProfileProvisioner(ApplicationDbContext db, IPasswordHasher hasher)
{
    public async Task<string?> Create(object profile, string? password, CancellationToken ct, string? linkedGmail = null)
    {
        if (password == null || password.Length is < 6 or > 128)
        {
            return "Mật khẩu ban đầu cần từ 6 đến 128 ký tự.";
        }

        var (rawEmail, rawName, role) = profile switch
        {
            Student s => (s.Email, s.FullName, "Student"),
            Instructor i => (i.Email, i.FullName, "Instructor"),
            _ => throw new ArgumentException("Unsupported profile type.", nameof(profile))
        };

        var email = rawEmail.Trim().ToLowerInvariant();
        var fullName = rawName.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(fullName))
        {
            return "Vui lòng nhập đầy đủ họ tên và email hợp lệ.";
        }

        string? normalizedLinkedGmail = null;
        if (!string.IsNullOrWhiteSpace(linkedGmail))
        {
            var gmailValidation = GmailAddressValidator.Validate(linkedGmail);
            if (!gmailValidation.IsValid)
            {
                return $"Gmail liên kết không hợp lệ: {gmailValidation.Message}";
            }

            normalizedLinkedGmail = gmailValidation.NormalizedGmail;
        }
        else if (GmailAddressValidator.TryValidate(email, out var emailAsGmail))
        {
            normalizedLinkedGmail = emailAsGmail.NormalizedGmail;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (await db.Users.AnyAsync(u => u.Email.Trim().ToLower() == email, ct))
        {
            return "Email đã có tài khoản.";
        }

        if (normalizedLinkedGmail is not null &&
            await db.Users.AnyAsync(u => u.LinkedGmail != null && u.LinkedGmail.Trim().ToLower() == normalizedLinkedGmail, ct))
        {
            return "Địa chỉ Gmail liên kết đã được dùng cho một tài khoản khác.";
        }

        var account = new UserAccount
        {
            Email = email,
            FullName = fullName,
            Role = role,
            PasswordHash = hasher.Hash(password),
            MustChangePassword = true,
            IsActive = true,
            LinkedGmail = normalizedLinkedGmail,
            CreatedAtUtc = DateTime.UtcNow
        };

        db.Users.Add(account);

        try
        {
            await db.SaveChangesAsync(ct);

            if (profile is Student student)
            {
                student.Email = email;
                student.FullName = fullName;
                student.StudentCode = student.StudentCode.Trim();

                var existingStudent = await db.Students
                    .SingleOrDefaultAsync(s => s.Email.Trim().ToLower() == email, ct);

                if (existingStudent is not null)
                {
                    if (existingStudent.UserId.HasValue)
                    {
                        await tx.RollbackAsync(ct);
                        return "Hồ sơ sinh viên với email này đã được liên kết tài khoản.";
                    }

                    existingStudent.UserId = account.Id;
                    existingStudent.Email = email;
                    student.Id = existingStudent.Id;
                    student.UserId = account.Id;
                }
                else
                {
                    student.UserId = account.Id;
                    db.Students.Add(student);
                }
            }
            else if (profile is Instructor instructor)
            {
                instructor.Email = email;
                instructor.FullName = fullName;
                instructor.Department = instructor.Department.Trim();
                instructor.InstructorCode = string.IsNullOrWhiteSpace(instructor.InstructorCode)
                    ? null
                    : instructor.InstructorCode.Trim().ToUpperInvariant();

                var existingInstructor = await db.Instructors
                    .SingleOrDefaultAsync(i => i.Email.Trim().ToLower() == email, ct);

                if (existingInstructor is not null)
                {
                    if (existingInstructor.UserId.HasValue)
                    {
                        await tx.RollbackAsync(ct);
                        return "Hồ sơ giảng viên với email này đã được liên kết tài khoản.";
                    }

                    existingInstructor.UserId = account.Id;
                    existingInstructor.Email = email;
                    instructor.Id = existingInstructor.Id;
                    instructor.UserId = account.Id;
                }
                else
                {
                    instructor.UserId = account.Id;
                    db.Instructors.Add(instructor);
                }
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return null;
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync(ct);
            return "Mã số hoặc email đã tồn tại.";
        }
    }
}
