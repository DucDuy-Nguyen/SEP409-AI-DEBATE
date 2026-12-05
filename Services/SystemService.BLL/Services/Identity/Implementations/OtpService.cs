using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.DAL.Repositories.Identity.Interfaces;

namespace SystemService.BLL.Services.Identity.Implementations
{
    public class OtpService : IOtpService
    {
        private readonly IOtpCacheService _otpCacheService;
        private readonly IUserRepository _userRepository;
        private readonly IEmailService _emailService;

        public OtpService(
            IOtpCacheService otpCacheService,
            IUserRepository userRepository,
            IEmailService emailService)
        {
            _otpCacheService = otpCacheService;
            _userRepository = userRepository;
            _emailService = emailService;
        }

        public async Task<ApiResponse<object>> SendOtpAsync(string email, string type, CancellationToken cancellationToken = default)
        {
            var normalizedEmail = email.Trim().ToLowerInvariant();
            var normalizedType = type.Trim();

            if (normalizedType.Equals("Registration", StringComparison.OrdinalIgnoreCase))
            {
                var existingUser = await _userRepository.GetByEmailAsync(normalizedEmail, cancellationToken);
                if (existingUser != null && existingUser.IsEmailVerified)
                {
                    return ApiResponse<object>.FailureResponse("Email này đã được đăng ký và xác thực.");
                }
            }
            else if (normalizedType.Equals("ForgotPassword", StringComparison.OrdinalIgnoreCase))
            {
                var user = await _userRepository.GetByEmailAsync(normalizedEmail, cancellationToken);
                if (user == null)
                {
                    return ApiResponse<object>.FailureResponse("Không tìm thấy tài khoản với địa chỉ email này.");
                }
            }
            else
            {
                return ApiResponse<object>.FailureResponse("Loại yêu cầu OTP không hợp lệ.");
            }

            var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
            var expiry = TimeSpan.FromMinutes(5);

            // Lưu trực tiếp vào Cache với TTL 5 phút (ghi đè và tự động hủy mã cũ)
            await _otpCacheService.SaveOtpAsync(normalizedEmail, code, normalizedType, expiry, cancellationToken);

            var purposeDisplay = normalizedType.Equals("Registration", StringComparison.OrdinalIgnoreCase)
                ? "Đăng ký tài khoản"
                : "Đặt lại mật khẩu";

            await _emailService.SendOtpEmailAsync(normalizedEmail, code, purposeDisplay, cancellationToken);

            return ApiResponse<object>.SuccessResponse(new { }, $"Đã gửi mã OTP thành công đến {normalizedEmail}. Mã có hiệu lực trong 5 phút.");
        }

        public async Task<ApiResponse<object>> VerifyOtpAsync(string email, string code, string type, CancellationToken cancellationToken = default)
        {
            var cachedOtp = await _otpCacheService.GetOtpAsync(email, type, cancellationToken);
            if (cachedOtp == null || !string.Equals(cachedOtp.Code, code.Trim(), StringComparison.Ordinal))
            {
                return ApiResponse<object>.FailureResponse("Mã OTP không chính xác hoặc đã hết hạn. Vui lòng kiểm tra lại hoặc yêu cầu mã mới.");
            }

            return ApiResponse<object>.SuccessResponse(new { Verified = true }, "Mã OTP hợp lệ.");
        }

        public async Task<bool> ValidateAndConsumeOtpAsync(string email, string code, string type, CancellationToken cancellationToken = default)
        {
            var cachedOtp = await _otpCacheService.GetOtpAsync(email, type, cancellationToken);
            if (cachedOtp == null || !string.Equals(cachedOtp.Code, code.Trim(), StringComparison.Ordinal))
            {
                return false;
            }

            // Xóa OTP khỏi cache ngay khi sử dụng để tránh replay
            await _otpCacheService.RemoveOtpAsync(email, type, cancellationToken);
            return true;
        }
    }
}
