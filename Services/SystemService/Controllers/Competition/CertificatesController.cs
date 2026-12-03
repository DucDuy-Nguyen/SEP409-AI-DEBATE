using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Certificate;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>Official tournament certificates: issue, my-certificates, verify (public), download payload, and admin revoke.</summary>
    [ApiController]
    [Route("api/certificates")]
    public class CertificatesController : ControllerBase
    {
        private readonly ICertificateService _service;

        public CertificatesController(ICertificateService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;
        private bool IsAdmin => User.IsInRole("Admin");
        private IActionResult NoUser() => Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

        /// <summary>Organizer / Admin overview: eligible recipients (from real results) and issued certificates for a tournament.</summary>
        [Authorize]
        [HttpGet("tournament/{tournamentId:int}")]
        public async Task<IActionResult> GetTournamentOverview(int tournamentId, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.GetTournamentOverviewAsync(userId, IsAdmin, tournamentId, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Issue a single official certificate for an eligible recipient (BR-01..BR-04, BR-09, BR-14).</summary>
        [Authorize]
        [HttpPost("issue")]
        public async Task<IActionResult> Issue([FromBody] IssueCertificateRequest request, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.IssueAsync(userId, IsAdmin, request, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Batch issue certificates for multiple eligible recipients in one tournament.</summary>
        [Authorize]
        [HttpPost("issue-batch")]
        public async Task<IActionResult> IssueBatch([FromBody] BatchIssueCertificatesRequest request, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.BatchIssueAsync(userId, IsAdmin, request, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Debater's own received certificates.</summary>
        [Authorize]
        [HttpGet("my-certificates")]
        public async Task<IActionResult> GetMyCertificates(CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.GetMyCertificatesAsync(userId, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Certificate detail (recipient, owning organizer, or admin).</summary>
        [Authorize]
        [HttpGet("{id:long}")]
        public async Task<IActionResult> GetById(long id, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.GetByIdAsync(userId, IsAdmin, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Authorized download payload for rendering/exporting PNG/PDF (checks recipient/organizer/admin access).</summary>
        [Authorize]
        [HttpGet("{id:long}/download")]
        public async Task<IActionResult> Download(long id, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.GetByIdAsync(userId, IsAdmin, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Public anonymous certificate verification by unique CertificateCode (rate limited).</summary>
        [AllowAnonymous]
        [EnableRateLimiting("certificate-verify")]
        [HttpGet("verify/{certificateCode}")]
        public async Task<IActionResult> Verify(string certificateCode, CancellationToken ct)
        {
            var r = await _service.VerifyByCodeAsync(certificateCode, ct);
            return Ok(r);
        }

        /// <summary>Admin revokes a certificate with a mandatory reason (BR-06, BR-07, BR-11).</summary>
        [Authorize(Roles = "Admin")]
        [HttpPatch("{id:long}/revoke")]
        public async Task<IActionResult> Revoke(long id, [FromBody] RevokeCertificateRequest request, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.RevokeAsync(userId, IsAdmin, id, request, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Admin list of all certificates with search & status filter.</summary>
        [Authorize(Roles = "Admin")]
        [HttpGet("admin")]
        public async Task<IActionResult> ListForAdmin(
            [FromQuery] string? search,
            [FromQuery] string? status,
            [FromQuery] int? tournamentId,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken ct = default)
        {
            var r = await _service.ListForAdminAsync(search, status, tournamentId, page, pageSize, ct);
            return Ok(r);
        }
    }
}

