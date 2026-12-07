using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public interface IJwtTokenService
{
    (string Token, DateTime ExpiresAt) Create(UserAccount user);
}
