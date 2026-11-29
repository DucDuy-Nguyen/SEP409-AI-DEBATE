using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;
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
            string? normalizedType = null;
            if (!string.IsNullOrWhiteSpace(type))
            {
                normalizedType = type.Trim().ToUpperInvariant();
                if (normalizedType is not (PackageConstants.PackageTypeDebater or PackageConstants.PackageTypeOrganizer))
                {
                    return ApiResponse<List<ServicePackageResponse>>.FailureResponse(
                        "Invalid package type. Supported values: DEBATER, ORGANIZER.");
                }
            }

            var packages = await _packageRepository.GetActiveByTypeAsync(normalizedType, cancellationToken);
            var response = packages.Select(p => new ServicePackageResponse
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
            }).ToList();

            return ApiResponse<List<ServicePackageResponse>>.SuccessResponse(response);
        }
    }
}
