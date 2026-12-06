using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Review;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>The organizer side of the admin review: documents, submit, withdraw. Admins may read and download.</summary>
    [ApiController]
    [Authorize]
    [Route("api/competitions/{id:int}")]
    public class CompetitionReviewController : ControllerBase
    {
        private const long MaxUploadBytes = 10L * 1024 * 1024 + 1024 * 1024;
        private readonly ICompetitionReviewService _service;

        public CompetitionReviewController(ICompetitionReviewService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;
        private bool IsAdmin => User.IsInRole("Admin");
        private IActionResult NoUser() => Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

        public sealed class UploadCompetitionDocumentForm
        {
            public IFormFile? File { get; set; }
            public string? DocumentType { get; set; }
            public string? Note { get; set; }
        }

        [HttpGet("review")]
        public async Task<IActionResult> GetReview(int id, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.GetReviewAsync(userId, IsAdmin, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>multipart: "file", "documentType" (see review.documentTypes), optional "note".</summary>
        [HttpPost("documents")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxUploadBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
        public async Task<IActionResult> Upload(int id, [FromForm] UploadCompetitionDocumentForm form, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            if (form.File == null) return BadRequest(ApiResponse<object>.FailureResponse("file is required."));
            await using var stream = form.File.OpenReadStream();
            var r = await _service.UploadDocumentAsync(userId, id, form.DocumentType, form.Note,
                form.File.FileName, form.File.ContentType, form.File.Length, stream, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpDelete("documents/{documentId:long}")]
        public async Task<IActionResult> Delete(int id, long documentId, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.DeleteDocumentAsync(userId, id, documentId, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpGet("documents/{documentId:long}/content")]
        public async Task<IActionResult> Content(int id, long documentId, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.OpenDocumentAsync(userId, IsAdmin, id, documentId, ct);
            if (!r.Success) return CompetitionHttpErrors.Map(this, r);
            return File(r.Data!.Stream, r.Data.ContentType, r.Data.FileName);
        }

        [HttpPost("submit-review")]
        public async Task<IActionResult> Submit(int id, [FromBody] SubmitCompetitionReviewRequest? request, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.SubmitAsync(userId, id, request ?? new SubmitCompetitionReviewRequest(), ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        public sealed class UploadChampionCertificateForm
        {
            public IFormFile? File { get; set; }
            public string? Note { get; set; }
            public int? RecipientUserId { get; set; }
            public string? Achievement { get; set; }
        }

        [HttpGet("champion-certificates")]
        public async Task<IActionResult> ListChampionCertificates(int id, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.GetChampionCertificatesAsync(userId, IsAdmin, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>multipart: "file" (PNG/JPG/PDF/DOC/DOCX), optional "note". Allowed only after completion with a champion.</summary>
        [HttpPost("champion-certificates")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxUploadBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
        public async Task<IActionResult> UploadChampionCertificate(int id, [FromForm] UploadChampionCertificateForm form, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            if (form.File == null) return BadRequest(ApiResponse<object>.FailureResponse("file is required."));
            await using var stream = form.File.OpenReadStream();
            var r = await _service.UploadChampionCertificateAsync(userId, id, form.Note,
                form.File.FileName, form.File.ContentType, form.File.Length, stream, ct,
                form.RecipientUserId, form.Achievement);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("champion-certificates/{documentId:long}/publish")]
        public async Task<IActionResult> PublishChampionCertificate(int id, long documentId, [FromBody] PublishChampionCertificateRequest? request, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.PublishChampionCertificateAsync(userId, id, documentId, request, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpGet("/api/competitions/my-custom-certificates")]
        public async Task<IActionResult> MyPublishedCustomCertificates(CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.GetMyPublishedCustomCertificatesAsync(userId, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpDelete("champion-certificates/{documentId:long}")]
        public async Task<IActionResult> DeleteChampionCertificate(int id, long documentId, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.DeleteChampionCertificateAsync(userId, id, documentId, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpGet("champion-certificates/{documentId:long}/content")]
        public async Task<IActionResult> ChampionCertificateContent(int id, long documentId, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.OpenChampionCertificateAsync(userId, IsAdmin, id, documentId, ct);
            if (!r.Success) return CompetitionHttpErrors.Map(this, r);
            return File(r.Data!.Stream, r.Data.ContentType, r.Data.FileName);
        }

        [HttpPost("withdraw-review")]
        public async Task<IActionResult> Withdraw(int id, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.WithdrawAsync(userId, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }
    }

    /// <summary>The admin review queue.</summary>
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("api/admin/competition-reviews")]
    public class AdminCompetitionReviewsController : ControllerBase
    {
        private readonly ICompetitionReviewService _service;

        public AdminCompetitionReviewsController(ICompetitionReviewService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;

        /// <summary>status: Pending (default), Approved, Rejected, NotSubmitted or All.</summary>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? keyword,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
            => Ok(await _service.ListForAdminAsync(status, keyword, page, pageSize, ct));

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id, CancellationToken ct)
        {
            var r = await _service.GetForAdminAsync(id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("{id:int}/approve")]
        public async Task<IActionResult> Approve(int id, [FromBody] CompetitionReviewDecisionRequest? request, CancellationToken ct)
        {
            if (UserId is not int adminId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.ApproveAsync(adminId, id, request ?? new CompetitionReviewDecisionRequest(), ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("{id:int}/reject")]
        public async Task<IActionResult> Reject(int id, [FromBody] CompetitionReviewDecisionRequest? request, CancellationToken ct)
        {
            if (UserId is not int adminId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.RejectAsync(adminId, id, request ?? new CompetitionReviewDecisionRequest(), ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }
    }
}
