using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.Services.Identity.Interfaces;

namespace SystemService.Controllers.Identity
{
    [ApiController]
    [Route("api/organizer/verification")]
    [Authorize(Roles = "Organizer,Admin")]
    public sealed class OrganizerVerificationController : ControllerBase
    {
        private const long MaxRequestBytes = 55L * 1024 * 1024; // up to 10 files x 5MB + multipart overhead
        private readonly IOrganizerVerificationService _service;

        public OrganizerVerificationController(IOrganizerVerificationService service)
        {
            _service = service;
        }

        private int? CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        public sealed class SubmitVerificationForm
        {
            public string OrganizationType { get; set; } = string.Empty;
            public string? OrganizationName { get; set; }
            public string RepresentativeName { get; set; } = string.Empty;
            public string? RepresentativeRole { get; set; }
            public string ContactPhone { get; set; } = string.Empty;
            public string? OrganizationTaxOrCode { get; set; }
            public string? OfficialLinkUrl { get; set; }
            public bool LegalDeclarationAccepted { get; set; }
            public bool RequestJudgingAuthority { get; set; }
            public string? JudgingExperienceSummary { get; set; }
            public bool CodeOfConductAccepted { get; set; }
            public List<string> DocTypes { get; set; } = new();
            public List<IFormFile> Files { get; set; } = new();
        }

        [HttpGet]
        public async Task<IActionResult> GetMine(CancellationToken ct)
        {
            if (CurrentUserId is not int userId)
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var res = await _service.GetMyVerificationAsync(userId, ct);
            return res.Success ? Ok(res) : BadRequest(res);
        }

        [HttpPost]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
        public async Task<IActionResult> Submit([FromForm] SubmitVerificationForm form, CancellationToken ct)
        {
            if (CurrentUserId is not int userId)
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

            var files = form.Files ?? new List<IFormFile>();
            var docTypes = form.DocTypes ?? new List<string>();
            if (files.Count != docTypes.Count)
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Số lượng tệp tải lên và loại giấy tờ (docTypes) không khớp."));
            }

            var streams = new List<System.IO.Stream>();
            try
            {
                var docs = new List<VerificationDocumentUploadItem>();
                for (int i = 0; i < files.Count; i++)
                {
                    var file = files[i];
                    var stream = file.OpenReadStream();
                    streams.Add(stream);
                    docs.Add(new VerificationDocumentUploadItem
                    {
                        DocType = docTypes[i],
                        FileName = file.FileName,
                        ContentType = file.ContentType,
                        Length = file.Length,
                        Content = stream,
                    });
                }

                var req = new SubmitOrganizerVerificationRequest
                {
                    OrganizationType = form.OrganizationType,
                    OrganizationName = form.OrganizationName,
                    RepresentativeName = form.RepresentativeName,
                    RepresentativeRole = form.RepresentativeRole,
                    ContactPhone = form.ContactPhone,
                    OrganizationTaxOrCode = form.OrganizationTaxOrCode,
                    OfficialLinkUrl = form.OfficialLinkUrl,
                    LegalDeclarationAccepted = form.LegalDeclarationAccepted,
                    RequestJudgingAuthority = form.RequestJudgingAuthority,
                    JudgingExperienceSummary = form.JudgingExperienceSummary,
                    CodeOfConductAccepted = form.CodeOfConductAccepted,
                    Documents = docs,
                };

                var res = await _service.SubmitAsync(userId, req, ct);
                if (!res.Success)
                {
                    if (res.Code == "VERIFICATION_ALREADY_PENDING") return Conflict(res);
                    return BadRequest(res);
                }
                return Ok(res);
            }
            finally
            {
                foreach (var s in streams)
                    await s.DisposeAsync();
            }
        }

        [HttpGet("documents/{documentId:long}")]
        public async Task<IActionResult> GetDocument(long documentId, CancellationToken ct)
        {
            if (CurrentUserId is not int userId)
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

            var res = await _service.OpenMyDocumentAsync(userId, documentId, ct);
            if (!res.Success) return NotFound(res);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(res.Data!.Stream, res.Data.ContentType, res.Data.FileName);
        }
    }
}

