using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>The cover image of a competition (imageUrl in the competition responses points here).</summary>
    [ApiController]
    [Route("api/competitions/{id:int}/image")]
    public class CompetitionImageController : ControllerBase
    {
        private const long MaxUploadBytes = CompetitionImages.MaxBytes + 1024 * 1024; // multipart overhead
        private readonly ICompetitionImageService _service;

        public CompetitionImageController(ICompetitionImageService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;

        public sealed class UploadCompetitionImageForm
        {
            public IFormFile? File { get; set; }
        }

        /// <summary>
        /// Anonymous on purpose: an &lt;img&gt; tag sends no bearer token. Not found when there is no image or the
        /// competition is blocked. The URL carries a version (?v=), so the response may be cached.
        /// </summary>
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Get(int id, CancellationToken ct)
        {
            var r = await _service.OpenAsync(id, ct);
            if (!r.Success) return CompetitionHttpErrors.Map(this, r);
            // Short: a removed image or a blocked competition stops showing within minutes
            Response.Headers.CacheControl = "public, max-age=300";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(r.Data!.Stream, r.Data.ContentType);
        }

        /// <summary>multipart: "file" (PNG, JPG or WebP, at most 50 MB). The competition's organizer only; replaces the image.</summary>
        [HttpPut]
        [Authorize]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxUploadBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
        public async Task<IActionResult> Upload(int id, [FromForm] UploadCompetitionImageForm form, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            if (form.File == null) return BadRequest(ApiResponse<object>.FailureResponse("file is required."));
            await using var stream = form.File.OpenReadStream();
            var r = await _service.UploadAsync(userId, id, form.File.ContentType, form.File.Length, stream, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>The organizer, or an admin.</summary>
        [HttpDelete]
        [Authorize]
        public async Task<IActionResult> Delete(int id, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.DeleteAsync(userId, User.IsInRole("Admin"), id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }
    }
}
