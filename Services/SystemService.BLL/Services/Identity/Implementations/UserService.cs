using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity.Users;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.DAL.Repositories.Identity.Interfaces;

namespace SystemService.BLL.Services.Identity.Implementations
{
    public class UserService : IUserService
    {
        private readonly IUserRepository _userRepository;
        private readonly IMediaStorage? _mediaStorage;

        public UserService(IUserRepository userRepository, IMediaStorage? mediaStorage = null)
        {
            _userRepository = userRepository;
            _mediaStorage = mediaStorage;
        }

        private static UserProfileResponse MapToProfileResponse(DAL.Entities.Identity.User user, System.Collections.Generic.List<string> roles) =>
            new UserProfileResponse
            {
                UserId = user.UserId,
                UserCode = user.UserCode,
                FullName = user.FullName,
                Email = user.Email,
                AvatarUrl = user.AvatarUrl,
                DateOfBirth = user.DateOfBirth,
                Gender = user.Gender,
                PhoneNumber = user.PhoneNumber,
                OrganizationName = user.OrganizationName,
                OrganizationType = user.OrganizationType,
                OrganizerVerificationStatus = user.OrganizerVerificationStatus,
                OrganizerVerifiedAt = user.OrganizerVerifiedAt,
                CanJudgeMatches = user.CanJudgeMatches,
                IsEmailVerified = user.IsEmailVerified,
                IsActive = user.IsActive,
                CreatedAt = user.CreatedAt,
                UpdatedAt = user.UpdatedAt,
                Roles = roles
            };

        public async Task<ApiResponse<UserProfileResponse>> GetMyProfileAsync(int userId, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetUserWithRolesAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("User not found.");
            }

            var roles = user.UserRoles.Select(ur => ur.Role.RoleName).ToList();
            return ApiResponse<UserProfileResponse>.SuccessResponse(MapToProfileResponse(user, roles), "User profile retrieved successfully.");
        }

        public async Task<ApiResponse<UserProfileResponse>> UpdateMyProfileAsync(int userId, UpdateProfileRequest request, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetUserWithRolesAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("User not found.");
            }

            user.FullName = request.FullName.Trim();
            if (request.AvatarUrl != null)
            {
                user.AvatarUrl = string.IsNullOrWhiteSpace(request.AvatarUrl) ? null : request.AvatarUrl.Trim();
            }
            user.DateOfBirth = request.DateOfBirth;
            user.Gender = request.Gender;
            user.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
            if (request.OrganizationType != null)
            {
                user.OrganizationType = string.IsNullOrWhiteSpace(request.OrganizationType) ? null : request.OrganizationType.Trim();
            }
            if (request.OrganizationName != null)
            {
                user.OrganizationName = string.IsNullOrWhiteSpace(request.OrganizationName) ? null : request.OrganizationName.Trim();
            }
            user.UpdatedAt = DateTime.UtcNow;

            await _userRepository.UpdateAsync(user, cancellationToken);

            var roles = user.UserRoles.Select(ur => ur.Role.RoleName).ToList();
            return ApiResponse<UserProfileResponse>.SuccessResponse(MapToProfileResponse(user, roles), "Cập nhật thông tin tài khoản thành công.");
        }

        public async Task<ApiResponse<UserProfileResponse>> UploadMyAvatarAsync(
            int userId,
            string? contentType,
            long length,
            Stream content,
            CancellationToken cancellationToken = default)
        {
            if (_mediaStorage == null)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("Không thể cập nhật ảnh đại diện. Vui lòng thử lại.");
            }

            var mime = (contentType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
            if (!UserAvatars.AllowedTypes.TryGetValue(mime, out var extension))
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("Định dạng ảnh không được hỗ trợ.");
            }

            if (length <= 0 || length > UserAvatars.MaxBytes)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("Dung lượng ảnh không được vượt quá 50 MB.");
            }

            var user = await _userRepository.GetUserWithRolesAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("Không tìm thấy tài khoản người dùng.");
            }

            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            if (buffer.Length <= 0 || buffer.Length > UserAvatars.MaxBytes)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("Dung lượng ảnh không được vượt quá 50 MB.");
            }
            if (buffer.Length != length)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("Không thể xử lý ảnh. Vui lòng chọn ảnh khác.");
            }

            var validationError = ValidateAvatarBytes(mime, buffer);
            if (validationError != null)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse(validationError);
            }

            buffer.Position = 0;

            var fileName = $"{Guid.NewGuid():N}{extension}";
            var key = UserAvatars.BuildStorageKey(userId, fileName);
            await _mediaStorage.SaveAsync(key, buffer, cancellationToken);

            var previousAvatarUrl = user.AvatarUrl;
            user.AvatarUrl = UserAvatars.BuildUrl(userId, fileName);
            user.UpdatedAt = DateTime.UtcNow;

            try
            {
                await _userRepository.UpdateAsync(user, cancellationToken);
            }
            catch
            {
                await _mediaStorage.DeleteAsync(key, CancellationToken.None);
                throw;
            }

            // Only remove the old managed avatar file AFTER the new avatar is persisted in DB
            if (UserAvatars.TryParseManagedKey(userId, previousAvatarUrl, out var previousKey) &&
                !string.Equals(previousKey, key, StringComparison.OrdinalIgnoreCase))
            {
                await _mediaStorage.DeleteAsync(previousKey, CancellationToken.None);
            }

            var roles = user.UserRoles.Select(ur => ur.Role.RoleName).ToList();
            return ApiResponse<UserProfileResponse>.SuccessResponse(MapToProfileResponse(user, roles), "Cập nhật ảnh đại diện thành công.");
        }

        public async Task<ApiResponse<UserProfileResponse>> DeleteMyAvatarAsync(int userId, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetUserWithRolesAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<UserProfileResponse>.FailureResponse("Không tìm thấy tài khoản người dùng.");
            }

            var previousAvatarUrl = user.AvatarUrl;
            user.AvatarUrl = null;
            user.UpdatedAt = DateTime.UtcNow;

            await _userRepository.UpdateAsync(user, cancellationToken);

            if (_mediaStorage != null && UserAvatars.TryParseManagedKey(userId, previousAvatarUrl, out var previousKey))
            {
                await _mediaStorage.DeleteAsync(previousKey, CancellationToken.None);
            }

            var roles = user.UserRoles.Select(ur => ur.Role.RoleName).ToList();
            return ApiResponse<UserProfileResponse>.SuccessResponse(MapToProfileResponse(user, roles), "Đã gỡ ảnh đại diện.");
        }

        public async Task<(Stream Stream, string ContentType)?> OpenAvatarAsync(int userId, string fileName, CancellationToken cancellationToken = default)
        {
            if (_mediaStorage == null || !UserAvatars.IsValidFileName(fileName) || !UserAvatars.TryGetContentType(fileName, out var contentType))
            {
                return null;
            }

            var key = UserAvatars.BuildStorageKey(userId, fileName);
            var stream = await _mediaStorage.OpenReadAsync(key, cancellationToken);
            if (stream == null)
            {
                return null;
            }

            return (stream, contentType);
        }

        private static string? ValidateAvatarBytes(string mime, MemoryStream buffer)
        {
            var rawSpan = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
            var headSpan = rawSpan.Slice(0, Math.Min(rawSpan.Length, 12));
            if (!UserAvatars.HasSignatureOf(mime, headSpan))
            {
                return "Định dạng ảnh không được hỗ trợ.";
            }

            if (UserAvatars.TryExtractDimensions(mime, rawSpan, out var width, out var height) &&
                (long)width * height > UserAvatars.MaxPixels)
            {
                return "Không thể xử lý ảnh. Vui lòng chọn ảnh khác.";
            }

            return null;
        }
    }
}
