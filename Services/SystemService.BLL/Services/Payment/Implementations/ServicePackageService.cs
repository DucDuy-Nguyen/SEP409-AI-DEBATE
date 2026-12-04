using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Payment.Interfaces;

namespace SystemService.BLL.Services.Payment.Implementations
{
    public class ServicePackageService : IServicePackageService
    {
        private readonly IServicePackageRepository _packageRepository;

        public ServicePackageService(IServicePackageRepository packageRepository)
        {
            _packageRepository = packageRepository;
        }

        public async Task<ApiResponse<List<ServicePackageResponse>>> GetActivePackagesAsync(
            string? type = null,
            CancellationToken cancellationToken = default)
        {
            var (valid, normalizedType, error) = NormalizeOptionalType(type);
            if (!valid)
            {
                return ApiResponse<List<ServicePackageResponse>>.FailureResponse(error!);
            }

            var packages = await _packageRepository.GetActiveByTypeAsync(normalizedType, cancellationToken);
            var response = packages.Select(MapPublic).ToList();
            return ApiResponse<List<ServicePackageResponse>>.SuccessResponse(response);
        }

        public async Task<ApiResponse<List<ServicePackageAdminResponse>>> GetAllPackagesAsync(
            string? type = null,
            CancellationToken cancellationToken = default)
        {
            var (valid, normalizedType, error) = NormalizeOptionalType(type);
            if (!valid)
            {
                return ApiResponse<List<ServicePackageAdminResponse>>.FailureResponse(error!);
            }

            var packages = await _packageRepository.GetAllByTypeAsync(normalizedType, cancellationToken);
            var response = packages.Select(MapAdmin).ToList();
            return ApiResponse<List<ServicePackageAdminResponse>>.SuccessResponse(response);
        }

        public async Task<ApiResponse<ServicePackageAdminResponse>> CreatePackageAsync(
            CreateServicePackageRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Request payload is required.");
            }

            var code = (request.PackageCode ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(code) || code.Length > 50)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Mã gói không hợp lệ (từ 1 đến 50 ký tự).");
            }

            var name = (request.PackageName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 150)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Tên gói không hợp lệ (từ 1 đến 150 ký tự).");
            }

            var type = (request.PackageType ?? string.Empty).Trim().ToUpperInvariant();
            if (type is not (PackageConstants.PackageTypeDebater or PackageConstants.PackageTypeOrganizer))
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse(
                    "Loại gói không hợp lệ. Chỉ hỗ trợ DEBATER hoặc ORGANIZER.");
            }

            if (request.PriceVnd <= 0)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Giá gói (VNĐ) phải lớn hơn 0.");
            }

            if (request.GrantedUses <= 0)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Số lượt cấp phải lớn hơn 0.");
            }

            var (scaleValid, normalizedScale, scaleError) = NormalizeScaleForType(type, request.CompetitionScale);
            if (!scaleValid)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse(scaleError!);
            }

            var duplicate = await _packageRepository.GetByCodeAsync(code, cancellationToken);
            if (duplicate != null)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureWithCode(
                    $"Mã gói '{code}' đã tồn tại.",
                    "PACKAGE_CODE_EXISTS");
            }

            var now = DateTime.UtcNow;
            var entity = new ServicePackage
            {
                PackageCode = code,
                PackageName = name,
                PackageType = type,
                PriceVnd = request.PriceVnd,
                GrantedUses = request.GrantedUses,
                CompetitionScale = normalizedScale,
                IsActive = request.IsActive,
                CreatedAt = now,
                UpdatedAt = now
            };

            await _packageRepository.AddAsync(entity, cancellationToken);
            return ApiResponse<ServicePackageAdminResponse>.SuccessResponse(
                MapAdmin(entity),
                "Tạo gói dịch vụ thành công.");
        }

        public async Task<ApiResponse<ServicePackageAdminResponse>> PatchPackageAsync(
            int packageId,
            PatchServicePackageRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Request payload is required.");
            }

            var entity = await _packageRepository.GetByIdAsync(packageId, cancellationToken);
            if (entity == null)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureWithCode(
                    "Không tìm thấy gói dịch vụ.",
                    "PACKAGE_NOT_FOUND");
            }

            if (request.PackageCode != null)
            {
                var code = request.PackageCode.Trim().ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(code) || code.Length > 50)
                {
                    return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Mã gói không hợp lệ (từ 1 đến 50 ký tự).");
                }

                if (!string.Equals(entity.PackageCode, code, StringComparison.OrdinalIgnoreCase))
                {
                    var duplicate = await _packageRepository.GetByCodeAsync(code, cancellationToken);
                    if (duplicate != null && duplicate.PackageId != packageId)
                    {
                        return ApiResponse<ServicePackageAdminResponse>.FailureWithCode(
                            $"Mã gói '{code}' đã tồn tại.",
                            "PACKAGE_CODE_EXISTS");
                    }
                    entity.PackageCode = code;
                }
            }

            if (request.PackageName != null)
            {
                var name = request.PackageName.Trim();
                if (string.IsNullOrWhiteSpace(name) || name.Length > 150)
                {
                    return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Tên gói không hợp lệ (từ 1 đến 150 ký tự).");
                }
                entity.PackageName = name;
            }

            var nextType = entity.PackageType;
            if (request.PackageType != null)
            {
                nextType = request.PackageType.Trim().ToUpperInvariant();
                if (nextType is not (PackageConstants.PackageTypeDebater or PackageConstants.PackageTypeOrganizer))
                {
                    return ApiResponse<ServicePackageAdminResponse>.FailureResponse(
                        "Loại gói không hợp lệ. Chỉ hỗ trợ DEBATER hoặc ORGANIZER.");
                }
                entity.PackageType = nextType;
            }

            if (request.PriceVnd.HasValue)
            {
                if (request.PriceVnd.Value <= 0)
                {
                    return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Giá gói (VNĐ) phải lớn hơn 0.");
                }
                entity.PriceVnd = request.PriceVnd.Value;
            }

            if (request.GrantedUses.HasValue)
            {
                if (request.GrantedUses.Value <= 0)
                {
                    return ApiResponse<ServicePackageAdminResponse>.FailureResponse("Số lượt cấp phải lớn hơn 0.");
                }
                entity.GrantedUses = request.GrantedUses.Value;
            }

            var candidateScale = request.CompetitionScale ?? entity.CompetitionScale;
            var (scaleValid, normalizedScale, scaleError) = NormalizeScaleForType(nextType, candidateScale);
            if (!scaleValid)
            {
                return ApiResponse<ServicePackageAdminResponse>.FailureResponse(scaleError!);
            }
            entity.CompetitionScale = normalizedScale;

            if (request.IsActive.HasValue)
            {
                entity.IsActive = request.IsActive.Value;
            }

            entity.UpdatedAt = DateTime.UtcNow;
            await _packageRepository.UpdateAsync(entity, cancellationToken);

            return ApiResponse<ServicePackageAdminResponse>.SuccessResponse(
                MapAdmin(entity),
                "Cập nhật gói dịch vụ thành công.");
        }

        public async Task<ApiResponse<DeleteServicePackageResponse>> DeletePackageAsync(
            int packageId,
            CancellationToken cancellationToken = default)
        {
            var entity = await _packageRepository.GetByIdAsync(packageId, cancellationToken);
            if (entity == null)
            {
                return ApiResponse<DeleteServicePackageResponse>.FailureWithCode(
                    "Không tìm thấy gói dịch vụ.",
                    "PACKAGE_NOT_FOUND");
            }

            var hasRefs = await _packageRepository.HasReferencesAsync(packageId, cancellationToken);
            if (hasRefs)
            {
                entity.IsActive = false;
                entity.UpdatedAt = DateTime.UtcNow;
                await _packageRepository.UpdateAsync(entity, cancellationToken);

                return ApiResponse<DeleteServicePackageResponse>.SuccessResponse(
                    new DeleteServicePackageResponse
                    {
                        PackageId = entity.PackageId,
                        PackageCode = entity.PackageCode,
                        Deleted = false,
                        DeactivatedOnly = true
                    },
                    "Gói đã có giao dịch/quyền lợi người dùng nên hệ thống đã chuyển sang trạng thái Tạm ngưng bán thay vì xóa vĩnh viễn.");
            }

            await _packageRepository.DeleteAsync(entity, cancellationToken);
            return ApiResponse<DeleteServicePackageResponse>.SuccessResponse(
                new DeleteServicePackageResponse
                {
                    PackageId = entity.PackageId,
                    PackageCode = entity.PackageCode,
                    Deleted = true,
                    DeactivatedOnly = false
                },
                "Đã xóa gói dịch vụ thành công.");
        }

        private static (bool Valid, string? NormalizedType, string? Error) NormalizeOptionalType(string? type)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                return (true, null, null);
            }

            var normalizedType = type.Trim().ToUpperInvariant();
            if (normalizedType is not (PackageConstants.PackageTypeDebater or PackageConstants.PackageTypeOrganizer))
            {
                return (false, null, "Invalid package type. Supported values: DEBATER, ORGANIZER.");
            }

            return (true, normalizedType, null);
        }

        private static (bool Valid, string? NormalizedScale, string? Error) NormalizeScaleForType(string packageType, string? scale)
        {
            if (packageType == PackageConstants.PackageTypeDebater)
            {
                return (true, null, null);
            }

            var normalizedScale = (scale ?? string.Empty).Trim().ToUpperInvariant();
            if (normalizedScale is not (CreditRuleCodes.ScaleSmall or CreditRuleCodes.ScaleMedium or CreditRuleCodes.ScaleLarge))
            {
                return (false, null, "Gói Organizer bắt buộc phải chọn quy mô giải đấu: SMALL, MEDIUM hoặc LARGE.");
            }

            return (true, normalizedScale, null);
        }

        private static ServicePackageResponse MapPublic(ServicePackage p) => new()
        {
            PackageId = p.PackageId,
            PackageCode = p.PackageCode,
            PackageName = p.PackageName,
            PackageType = p.PackageType,
            PriceVnd = p.PriceVnd,
            Currency = "VND",
            GrantedUses = p.GrantedUses,
            CompetitionScale = p.CompetitionScale,
            IsActive = p.IsActive
        };

        private static ServicePackageAdminResponse MapAdmin(ServicePackage p) => new()
        {
            PackageId = p.PackageId,
            PackageCode = p.PackageCode,
            PackageName = p.PackageName,
            PackageType = p.PackageType,
            PriceVnd = p.PriceVnd,
            Currency = "VND",
            GrantedUses = p.GrantedUses,
            CompetitionScale = p.CompetitionScale,
            IsActive = p.IsActive,
            CreatedAt = p.CreatedAt,
            UpdatedAt = p.UpdatedAt
        };
    }
}
