using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Services.Payment.Interfaces;

namespace SystemService.Controllers.Payment
{
    [ApiController]
    [Route("api/service-packages")]
    public class ServicePackagesController : ControllerBase
    {
        private readonly IServicePackageService _servicePackageService;

        public ServicePackagesController(IServicePackageService servicePackageService)
        {
            _servicePackageService = servicePackageService;
        }

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> GetActivePackages(
            [FromQuery] string? type = null,
            CancellationToken cancellationToken = default)
        {
            var result = await _servicePackageService.GetActivePackagesAsync(type, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }
    }
}
