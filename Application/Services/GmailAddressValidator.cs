using System.Net;
using System.Net.Sockets;
using StudentManagement.Application.Models;

namespace StudentManagement.Application.Services;

public static class GmailAddressValidator
{
    public static GmailValidationResult Validate(string? input)
    {
        var raw = (input ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new GmailValidationResult(false, string.Empty, string.Empty, "Vui lòng nhập địa chỉ Gmail.");
        }

        if (raw.Length > 256 || raw.Any(char.IsWhiteSpace))
        {
            return new GmailValidationResult(false, raw, string.Empty, "Địa chỉ Gmail không được chứa khoảng trắng hoặc vượt quá 256 ký tự.");
        }

        var parts = raw.Split('@');
        if (parts.Length != 2 || string.IsNullOrEmpty(parts[0]) || string.IsNullOrEmpty(parts[1]))
        {
            return new GmailValidationResult(false, raw, string.Empty, "Địa chỉ email phải có dạng tennguoidung@gmail.com.");
        }

        var localPart = parts[0];
        var domain = parts[1];
        if (domain is not ("gmail.com" or "googlemail.com"))
        {
            return new GmailValidationResult(false, raw, string.Empty,
                $"Tên miền '@{domain}' không phải tài khoản Gmail. Vui lòng dùng địa chỉ kết thúc bằng @gmail.com.");
        }

        var plusIndex = localPart.IndexOf('+');
        var baseUser = plusIndex >= 0 ? localPart[..plusIndex] : localPart;
        var tag = plusIndex >= 0 ? localPart[(plusIndex + 1)..] : null;

        if (baseUser.Length is < 6 or > 30)
        {
            return new GmailValidationResult(false, raw, string.Empty,
                "Tên tài khoản Gmail (phần trước @gmail.com) phải từ 6 đến 30 ký tự theo quy định của Google.");
        }

        if (baseUser.StartsWith('.') || baseUser.EndsWith('.') || baseUser.Contains("..", StringComparison.Ordinal))
        {
            return new GmailValidationResult(false, raw, string.Empty,
                "Tên Gmail không được bắt đầu/kết thúc bằng dấu chấm hoặc chứa hai dấu chấm liên tiếp.");
        }

        foreach (var ch in baseUser)
        {
            var allowed = (ch is >= 'a' and <= 'z') || (ch is >= '0' and <= '9') || ch == '.';
            if (!allowed)
            {
                return new GmailValidationResult(false, raw, string.Empty,
                    "Tên Gmail chỉ được gồm chữ cái không dấu (a–z), chữ số (0–9) và dấu chấm (.).");
            }
        }

        if (tag is not null)
        {
            if (tag.Length == 0 || tag.Any(ch => !((ch is >= 'a' and <= 'z') || (ch is >= '0' and <= '9') || ch is '.' or '_' or '-')))
            {
                return new GmailValidationResult(false, raw, string.Empty,
                    "Phần bí danh sau dấu '+' của Gmail không hợp lệ.");
            }
        }

        var canonicalLocal = baseUser.Replace(".", string.Empty, StringComparison.Ordinal);
        var normalized = $"{localPart}@gmail.com";
        var canonical = $"{canonicalLocal}@gmail.com";

        return new GmailValidationResult(true, normalized, canonical, "Định dạng địa chỉ Gmail hợp lệ theo tiêu chuẩn Google.");
    }

    public static bool TryValidate(string? input, out GmailValidationResult result)
    {
        result = Validate(input);
        return result.IsValid;
    }

    public static string? CanonicalizeOrNull(string? input)
    {
        var result = Validate(input);
        return result.IsValid ? result.CanonicalGmail : null;
    }

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "—";
        }

        var parts = email.Trim().Split('@');
        if (parts.Length != 2)
        {
            return "***";
        }

        var local = parts[0];
        var domain = parts[1];
        if (local.Length <= 2)
        {
            return $"{local[0]}***@{domain}";
        }

        if (local.Length <= 5)
        {
            return $"{local[..2]}***@{domain}";
        }

        return $"{local[..2]}***{local[^2..]}@{domain}";
    }

    public static async Task<(bool Reachable, string Message)> CheckGoogleMailServerAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            var mxAddresses = await Dns.GetHostAddressesAsync("gmail-smtp-in.l.google.com", timeoutCts.Token);
            var smtpAddresses = await Dns.GetHostAddressesAsync("smtp.gmail.com", timeoutCts.Token);

            using var tcp = new TcpClient();
            await tcp.ConnectAsync("smtp.gmail.com", 587, timeoutCts.Token);
            if (tcp.Connected && mxAddresses.Length > 0 && smtpAddresses.Length > 0)
            {
                return (true, $"Máy chủ Gmail MX (gmail-smtp-in.l.google.com) và SMTP (smtp.gmail.com:587) kết nối trực tiếp thành công ({mxAddresses.Length} IP MX).");
            }

            return (false, "Không mở được kết nối tới cổng SMTP 587 của Gmail.");
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return (false, "Không thể kết nối trực tiếp tới máy chủ Gmail smtp.gmail.com:587 (kiểm tra mạng hoặc tường lửa).");
        }
    }
}
