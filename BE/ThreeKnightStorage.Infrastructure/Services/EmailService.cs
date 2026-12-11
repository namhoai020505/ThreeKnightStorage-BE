using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Infrastructure.Services;

public class EmailService : IEmailService
{
    private const int ImplicitTlsSmtpPort = 465;

    private readonly MailSettings _mailSettings;
    private readonly ILogger<EmailService> _logger;

    public EmailService(IOptions<MailSettings> mailOptions, ILogger<EmailService> logger)
    {
        _mailSettings = mailOptions.Value;
        _logger = logger;
    }

    public Task SendOtpEmailAsync(
        string toEmail,
        string fullName,
        string otpCode,
        int expiryMinutes,
        CancellationToken cancellationToken = default)
    {
        var senderNameEncoded = WebUtility.HtmlEncode(_mailSettings.SenderName);
        var subject = $"[{_mailSettings.SenderName}] Registration OTP Verification Code: {otpCode}";
        var htmlBody = BuildOtpEmailHtml(
            fullName,
            otpCode,
            expiryMinutes,
            introHtml: $"Thank you for registering an account with {senderNameEncoded}. Below is your OTP verification code:",
            actionHintHtml: $"This verification code is valid for <strong>{expiryMinutes} minutes</strong>. Please enter this code on the verification page to complete your account activation.",
            warningHtml: "* Notice: Do not share this OTP code with anyone to protect your account security.");

        return SendOtpMimeMessageAsync(toEmail, fullName, subject, htmlBody, cancellationToken);
    }

    public Task SendPasswordResetOtpEmailAsync(
        string toEmail,
        string fullName,
        string otpCode,
        int expiryMinutes,
        CancellationToken cancellationToken = default)
    {
        var senderNameEncoded = WebUtility.HtmlEncode(_mailSettings.SenderName);
        var subject = $"[{_mailSettings.SenderName}] Password Reset OTP Code: {otpCode}";
        var htmlBody = BuildOtpEmailHtml(
            fullName,
            otpCode,
            expiryMinutes,
            introHtml: $"We received a request to reset the password for your {senderNameEncoded} account. Below is your one-time verification code:",
            actionHintHtml: $"This verification code is valid for <strong>{expiryMinutes} minutes</strong>. Enter this code on the reset password page to set a new password.",
            warningHtml: "* Notice: If you did not request a password reset, please ignore this email and do not share this OTP code with anyone.");

        return SendOtpMimeMessageAsync(toEmail, fullName, subject, htmlBody, cancellationToken);
    }

    public async Task SendEmailAsync(
        string toEmail,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var message = BuildMimeMessage(toEmail, toEmail.Trim(), subject, htmlBody);
            await SendViaSmtpAsync(message, cancellationToken);
            _logger.LogInformation(EmailLogMessages.SentEmailSuccess, toEmail, subject);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, EmailLogMessages.SentEmailFailed, toEmail, ex.Message);
        }
    }

    private async Task SendOtpMimeMessageAsync(
        string toEmail,
        string fullName,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken)
    {
        var message = BuildMimeMessage(toEmail, fullName, subject, htmlBody);

        try
        {
            await SendViaSmtpAsync(message, cancellationToken);
            _logger.LogInformation(EmailLogMessages.SentOtpSuccess, toEmail);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, EmailLogMessages.SentOtpFailed, toEmail, ex.Message);
            throw new InvalidOperationException($"Failed to send OTP email via SMTP: {ex.Message}", ex);
        }
    }

    private MimeMessage BuildMimeMessage(string toEmail, string recipientName, string subject, string htmlBody)
    {
        var message = new MimeMessage();
        var fromAddress = string.IsNullOrWhiteSpace(_mailSettings.SenderEmail)
            ? _mailSettings.Username.Trim()
            : _mailSettings.SenderEmail.Trim();

        message.From.Add(new MailboxAddress(_mailSettings.SenderName, fromAddress));
        message.To.Add(new MailboxAddress(recipientName, toEmail.Trim()));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();
        return message;
    }

    private async Task SendViaSmtpAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient();
        var secureSocketOptions = !_mailSettings.EnableSsl
            ? SecureSocketOptions.None
            : _mailSettings.Port == ImplicitTlsSmtpPort
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;

        await client.ConnectAsync(_mailSettings.Host.Trim(), _mailSettings.Port, secureSocketOptions, cancellationToken);

        if (!string.IsNullOrWhiteSpace(_mailSettings.Username) && !string.IsNullOrWhiteSpace(_mailSettings.Password))
        {
            var username = _mailSettings.Username.Trim();
            var password = _mailSettings.Password.Trim().Replace(" ", "");
            await client.AuthenticateAsync(username, password, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    private string BuildOtpEmailHtml(
        string fullName,
        string otpCode,
        int expiryMinutes,
        string introHtml,
        string actionHintHtml,
        string warningHtml)
    {
        var safeSender = WebUtility.HtmlEncode(_mailSettings.SenderName);
        var safeName = WebUtility.HtmlEncode(fullName);
        var safeOtp = WebUtility.HtmlEncode(otpCode);

        return $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <style>
        body {{ font-family: 'Segoe UI', Arial, sans-serif; background-color: #f4f6f8; margin: 0; padding: 20px; }}
        .container {{ max-width: 560px; margin: auto; background: #ffffff; border-radius: 10px; padding: 30px; box-shadow: 0 4px 12px rgba(0,0,0,0.08); }}
        .header {{ text-align: center; border-bottom: 2px solid #0056b3; padding-bottom: 15px; margin-bottom: 25px; }}
        .header h1 {{ color: #0056b3; margin: 0; font-size: 24px; }}
        .greeting {{ font-size: 16px; color: #333333; margin-bottom: 15px; }}
        .otp-box {{ background-color: #f0f7ff; border: 2px dashed #0056b3; border-radius: 8px; text-align: center; padding: 20px; margin: 25px 0; }}
        .otp-code {{ font-size: 36px; font-weight: bold; letter-spacing: 8px; color: #0056b3; font-family: Consolas, monospace; }}
        .note {{ font-size: 14px; color: #666666; line-height: 1.6; }}
        .warning {{ font-size: 13px; color: #d9534f; margin-top: 15px; }}
        .footer {{ text-align: center; margin-top: 30px; padding-top: 15px; border-top: 1px solid #eeeeee; font-size: 12px; color: #999999; }}
    </style>
</head>
<body>
    <div class='container'>
        <div class='header'>
            <h1>{safeSender}</h1>
        </div>
        <p class='greeting'>Hello <strong>{safeName}</strong>,</p>
        <p class='note'>{introHtml}</p>
        
        <div class='otp-box'>
            <div class='otp-code'>{safeOtp}</div>
        </div>

        <p class='note'>{actionHintHtml}</p>
        <p class='warning'>{warningHtml}</p>

        <div class='footer'>
            <p>This is an automated email sent from {safeSender}. Please do not reply to this email.</p>
        </div>
    </div>
</body>
</html>";
    }
}
