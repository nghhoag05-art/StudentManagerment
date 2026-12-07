namespace StudentManagement.Infrastructure.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Key { get; set; } = string.Empty;
    public string Issuer { get; set; } = "StudentManagement";
    public string Audience { get; set; } = "StudentManagementClients";
    public int ExpiresMinutes { get; set; } = 60;
}
