using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;

namespace SystemService.Controllers.Payment
{
    [ApiController]
    [Route("api/admin/service-packages")]
    [Authorize(Roles = "Admin")]
    public class AdminServicePackagesController : ControllerBase
    {
        private readonly IServicePackageService _servicePackageService;

        public AdminServicePackagesController(IServicePackageService servicePackageService)
        {
            _servicePackageService = servicePackageService;
        }

        [HttpGet]
        public async Task<IActionResult> GetAllPackages(
            [FromQuery] string? type = null,
            CancellationToken cancellationToken = default)
        {
            var result = await _servicePackageService.GetAllPackagesAsync(type, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost]
        public async Task<IActionResult> CreatePackage(
            [FromBody] CreateServicePackageRequest request,
            CancellationToken cancellationToken = default)
        {
            var result = await _servicePackageService.CreatePackageAsync(request, cancellationToken);
            if (!result.Success)
            {
                if (result.Code == "PACKAGE_CODE_EXISTS")
                {
                    return Conflict(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPatch("{packageId:int}")]
        public async Task<IActionResult> PatchPackage(
            [FromRoute] int packageId,
            [FromBody] PatchServicePackageRequest request,
            CancellationToken cancellationToken = default)
        {
            var result = await _servicePackageService.PatchPackageAsync(packageId, request, cancellationToken);
            if (!result.Success)
            {
                if (result.Code == "PACKAGE_NOT_FOUND")
                {
                    return NotFound(result);
                }
                if (result.Code == "PACKAGE_CODE_EXISTS")
                {
                    return Conflict(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpDelete("{packageId:int}")]
        public async Task<IActionResult> DeletePackage(
            [FromRoute] int packageId,
            CancellationToken cancellationToken = default)
        {
            var result = await _servicePackageService.DeletePackageAsync(packageId, cancellationToken);
            if (!result.Success)
            {
                if (result.Code == "PACKAGE_NOT_FOUND")
                {
                    return NotFound(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }
    }
}

