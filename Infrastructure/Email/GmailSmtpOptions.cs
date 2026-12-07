namespace StudentManagement.Infrastructure.Email;

public sealed class GmailSmtpOptions
{
    public const string SectionName = "GmailSmtp";

    public bool Enabled { get; set; }
    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string SenderEmail { get; set; } = string.Empty;
    public string SenderName { get; set; } = "Campus Học vụ";
    public string AppPassword { get; set; } = string.Empty;
}
