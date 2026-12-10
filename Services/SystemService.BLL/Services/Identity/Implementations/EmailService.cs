using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;
using System;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Services.Identity.Interfaces;

namespace SystemService.BLL.Services.Identity.Implementations
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<EmailService> _logger;

        public EmailService(IConfiguration configuration, ILogger<EmailService> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        public async Task SendOtpEmailAsync(string toEmail, string otpCode, string purpose, CancellationToken cancellationToken = default)
        {
            var smtpServer = _configuration["EmailSettings:SmtpServer"] ?? "smtp.gmail.com";
            var smtpPort = int.TryParse(_configuration["EmailSettings:SmtpPort"], out int port) ? port : 587;
            var senderEmail = _configuration["EmailSettings:SenderEmail"] ?? "noreply@aidebate.com";
            var senderName = _configuration["EmailSettings:SenderName"] ?? "Nền tảng Tranh biện AI (ADPP)";
            var username = _configuration["EmailSettings:Username"];
            var password = _configuration["EmailSettings:Password"];
            var enableSsl = bool.TryParse(_configuration["EmailSettings:EnableSsl"], out bool ssl) && ssl;

            _logger.LogInformation("==========================================");
            _logger.LogInformation("OTP Code for [{ToEmail}] ({Purpose}): {OtpCode}", toEmail, purpose, otpCode);
            _logger.LogInformation("==========================================");

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                _logger.LogWarning("SMTP credentials not configured. OTP code logged to console output.");
                return;
            }

            try
            {
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(senderName, senderEmail));
                message.To.Add(new MailboxAddress("", toEmail));
                message.Subject = $"[{senderName}] Mã xác minh OTP: {otpCode}";

                var bodyBuilder = new BodyBuilder
                {
                    HtmlBody = $@"
                        <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; padding: 20px; border: 1px solid #e0e0e0; border-radius: 8px;'>
                            <h2 style='color: #4f46e5; text-align: center;'>{senderName}</h2>
                            <p>Xin chào,</p>
                            <p>Bạn đã yêu cầu mã xác minh OTP cho mục đích: <strong>{purpose}</strong>.</p>
                            <div style='background-color: #f3f4f6; padding: 15px; text-align: center; font-size: 28px; font-weight: bold; letter-spacing: 5px; color: #1f2937; border-radius: 6px; margin: 20px 0;'>
                                {otpCode}
                            </div>
                            <p>Mã này có hiệu lực trong vòng <strong>5 phút</strong>. Vui lòng không chia sẻ mã này với bất kỳ ai.</p>
                            <p style='margin-top: 30px; font-size: 12px; color: #6b7280; text-align: center;'>Trân trọng,<br/>Đội ngũ {senderName}</p>
                        </div>"
                };

                message.Body = bodyBuilder.ToMessageBody();

                using var client = new SmtpClient();
                var secureSocketOption = enableSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;
                await client.ConnectAsync(smtpServer, smtpPort, secureSocketOption, cancellationToken);
                await client.AuthenticateAsync(username, password, cancellationToken);
                await client.SendAsync(message, cancellationToken);
                await client.DisconnectAsync(true, cancellationToken);

                _logger.LogInformation("OTP email successfully sent to {ToEmail}", toEmail);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send OTP email to {ToEmail}. OTP logged above.", toEmail);
            }
        }

        public async Task SendJudgeInvitationAsync(string toEmail, string fullName, string competitionTitle, string? setupLink,
            CancellationToken cancellationToken = default)
        {
            var senderName = _configuration["EmailSettings:SenderName"] ?? "Nền tảng Tranh biện AI (ADPP)";
            var name = System.Net.WebUtility.HtmlEncode(fullName);
            var title = System.Net.WebUtility.HtmlEncode(competitionTitle);
            var action = setupLink == null
                ? "<p>Hãy đăng nhập bằng tài khoản hiện có của bạn để xem các trận được phân công.</p>"
                : $@"<p>Một tài khoản giám khảo đã được tạo cho email này. Hãy bấm nút dưới đây để tự đặt mật khẩu
                        (liên kết có hiệu lực trong <strong>72 giờ</strong> và chỉ dùng được một lần):</p>
                     <p style='text-align: center; margin: 24px 0;'>
                        <a href='{System.Net.WebUtility.HtmlEncode(setupLink)}' style='background-color: #4f46e5; color: #ffffff; padding: 12px 24px; border-radius: 6px; text-decoration: none;'>Đặt mật khẩu</a>
                     </p>
                     <p style='font-size: 12px; color: #6b7280;'>Tài khoản giám khảo chỉ dùng để chấm các trận được phân công và sẽ được khóa
                        vài ngày sau khi giải kết thúc. Nếu bạn không mong đợi email này, hãy bỏ qua nó.</p>";

            if (setupLink != null && !SmtpConfigured())
                _logger.LogInformation("Judge setup link for [{ToEmail}]: {SetupLink}", toEmail, setupLink);

            await SendAsync(toEmail, $"[{senderName}] Lời mời làm giám khảo giải \"{competitionTitle}\"", $@"
                        <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; padding: 20px; border: 1px solid #e0e0e0; border-radius: 8px;'>
                            <h2 style='color: #4f46e5; text-align: center;'>{senderName}</h2>
                            <p>Xin chào {name},</p>
                            <p>Ban tổ chức giải <strong>{title}</strong> đã mời bạn làm giám khảo.</p>
                            {action}
                            <p style='margin-top: 30px; font-size: 12px; color: #6b7280; text-align: center;'>Trân trọng,<br/>Đội ngũ {senderName}</p>
                        </div>", cancellationToken);
        }

        private bool SmtpConfigured()
            => !string.IsNullOrWhiteSpace(_configuration["EmailSettings:Username"])
               && !string.IsNullOrWhiteSpace(_configuration["EmailSettings:Password"]);

        /// <summary>Sends an HTML email; without SMTP credentials (local dev) it only logs a warning. Never throws.</summary>
        private async Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken)
        {
            if (!SmtpConfigured())
            {
                _logger.LogWarning("SMTP credentials not configured. Email \"{Subject}\" to {ToEmail} not sent.", subject, toEmail);
                return;
            }
            var smtpServer = _configuration["EmailSettings:SmtpServer"] ?? "smtp.gmail.com";
            var smtpPort = int.TryParse(_configuration["EmailSettings:SmtpPort"], out int port) ? port : 587;
            var senderEmail = _configuration["EmailSettings:SenderEmail"] ?? "noreply@aidebate.com";
            var senderName = _configuration["EmailSettings:SenderName"] ?? "Nền tảng Tranh biện AI (ADPP)";
            var enableSsl = bool.TryParse(_configuration["EmailSettings:EnableSsl"], out bool ssl) && ssl;
            try
            {
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(senderName, senderEmail));
                message.To.Add(new MailboxAddress("", toEmail));
                message.Subject = subject;
                message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

                using var client = new SmtpClient();
                await client.ConnectAsync(smtpServer, smtpPort, enableSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto, cancellationToken);
                await client.AuthenticateAsync(_configuration["EmailSettings:Username"], _configuration["EmailSettings:Password"], cancellationToken);
                await client.SendAsync(message, cancellationToken);
                await client.DisconnectAsync(true, cancellationToken);
                _logger.LogInformation("Email \"{Subject}\" sent to {ToEmail}", subject, toEmail);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send email \"{Subject}\" to {ToEmail}.", subject, toEmail);
            }
        }
    }
}
