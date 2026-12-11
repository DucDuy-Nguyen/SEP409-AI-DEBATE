using System.IO;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Judge;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>
    /// Judges invited by personal email: the owner invites, and a new account (JudgeOnly) sets its password with the
    /// emailed link. JudgeOnly accounts judge only their assigned matches and are locked a few days after the competition.
    /// </summary>
    [ApiController]
    public class JudgeAccountsController : ControllerBase
    {
        private readonly IJudgeAccountService _service;

        public JudgeAccountsController(IJudgeAccountService service) => _service = service;

        private int? ActorId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        /// <summary>Creator only: { judges: [{ email, fullName }], frontendOrigin? }. One result per email (partial success).</summary>
        [HttpPost("api/competitions/{id:int}/judges/invite")]
        [Authorize]
        public async Task<IActionResult> Invite(int id, [FromBody] InviteJudgesRequest request, CancellationToken ct)
        {
            if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var result = await _service.InviteAsync(id, actor, request, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        public sealed class InviteJudgesExcelForm
        {
            /// <summary>.xlsx with the columns Họ tên and Email (see the template).</summary>
            public IFormFile? File { get; set; }
            public string? FrontendOrigin { get; set; }
        }

        /// <summary>The Excel template: columns "Họ tên" and "Email", with two sample rows.</summary>
        [HttpGet("api/competitions/judges/invite-template")]
        [Authorize]
        public IActionResult InviteTemplate()
            => File(JudgeInviteExcel.BuildTemplate(), JudgeInviteExcel.ContentType, JudgeInviteExcel.TemplateFileName);

        /// <summary>
        /// Creator only. multipart: "file" (.xlsx, at most 1 MB, at most 50 judges) and optional "frontendOrigin".
        /// Same response as /invite; each result also has its Excel row.
        /// </summary>
        [HttpPost("api/competitions/{id:int}/judges/invite-excel")]
        [Authorize]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(JudgeInviteExcel.MaxBytes + 64 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = JudgeInviteExcel.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> InviteExcel(int id, [FromForm] InviteJudgesExcelForm form, CancellationToken ct)
        {
            if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            if (form.File == null || form.File.Length == 0)
                return BadRequest(ApiResponse<object>.FailureResponse("Hãy chọn file Excel (.xlsx)."));
            if (form.File.Length > JudgeInviteExcel.MaxBytes)
                return BadRequest(ApiResponse<object>.FailureResponse("File Excel tối đa 1 MB."));
            if (!string.Equals(Path.GetExtension(form.File.FileName), ".xlsx", System.StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse<object>.FailureResponse("Chỉ nhận file .xlsx. Hãy dùng file mẫu."));

            // ClosedXML needs a seekable stream
            using var buffer = new MemoryStream();
            await form.File.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            var result = await _service.InviteFromExcelAsync(id, actor, buffer, form.FrontendOrigin, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>The set-password page checks its link and shows who it is for.</summary>
        [HttpGet("api/judge-accounts/setup")]
        [AllowAnonymous]
        public async Task<IActionResult> GetSetup([FromQuery] string? token, CancellationToken ct)
        {
            var result = await _service.GetSetupInfoAsync(token, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }

        /// <summary>{ token, newPassword }: sets the password of the invited judge's account (the link then stops working).</summary>
        [HttpPost("api/judge-accounts/setup")]
        [AllowAnonymous]
        public async Task<IActionResult> CompleteSetup([FromBody] CompleteJudgeSetupRequest request, CancellationToken ct)
        {
            if (!ModelState.IsValid) return BadRequest(ApiResponse<object>.FailureResponse("Invalid request."));
            var result = await _service.CompleteSetupAsync(request, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
    }
}
