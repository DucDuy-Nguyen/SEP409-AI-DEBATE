using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.KnowledgeBase;
using SystemService.BLL.Services.KnowledgeBase.Interfaces;

namespace SystemService.Controllers
{
    [ApiController]
    [Route("api/knowledge-base")]
    [Authorize(Roles = "Lecturer,Organizer,Educator,Admin")]
    public class KnowledgeBaseController : ControllerBase
    {
        private readonly IKnowledgeBaseService _knowledgeBaseService;

        public KnowledgeBaseController(IKnowledgeBaseService knowledgeBaseService)
        {
            _knowledgeBaseService = knowledgeBaseService;
        }

        [HttpGet("stats")]
        public async Task<IActionResult> GetStats(CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.GetStatsAsync(cancellationToken);
            return StatusCode(code, body);
        }

        [HttpGet("sources")]
        public async Task<IActionResult> ListSources(
            [FromQuery] string? topic,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            var (code, body) = await _knowledgeBaseService.ListSourcesAsync(topic, page, pageSize, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpPost("sources")]
        public async Task<IActionResult> CreateSource(
            [FromBody] CreateKnowledgeSourceRequest request,
            CancellationToken cancellationToken)
        {
            if (!User.IsInRole("Admin"))
            {
                request.AutoApprove = false;
            }
            var (code, body) = await _knowledgeBaseService.CreateSourceAsync(request, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpGet("template")]
        public async Task<IActionResult> DownloadTemplate(CancellationToken cancellationToken)
        {
            var (code, bytes, contentType, error) = await _knowledgeBaseService.DownloadTemplateAsync(cancellationToken);
            if (bytes == null)
            {
                return StatusCode(code, ApiResponse<object>.FailureResponse(error ?? "Không thể tải file mẫu."));
            }
            return File(bytes, contentType, "knowledge_base_template.xlsx");
        }

        public sealed class UploadKnowledgeSourceFormRequest
        {
            public IFormFile? File { get; set; }
            public string? Topic { get; set; }
            public string? Title { get; set; }
            public string? Url { get; set; }
            public string? Citation { get; set; }
            public string? PublishedDate { get; set; }
            public bool AutoApprove { get; set; } = false;
            public int ChunkSentences { get; set; } = 3;
            public int ChunkOverlap { get; set; } = 1;
        }

        [HttpPost("sources/upload")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(16 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 16 * 1024 * 1024)]
        public async Task<IActionResult> UploadSourceFile(
            [FromForm] UploadKnowledgeSourceFormRequest form,
            CancellationToken cancellationToken = default)
        {
            if (form.File == null || form.File.Length == 0)
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Vui lòng chọn file (.xlsx, .csv, .docx, .txt) để tải lên."));
            }

            var autoApprove = User.IsInRole("Admin") && form.AutoApprove;
            await using var stream = form.File.OpenReadStream();
            var (code, body) = await _knowledgeBaseService.UploadSourceFileAsync(
                stream,
                form.File.FileName,
                form.File.ContentType,
                form.Topic,
                form.Title,
                form.Url,
                form.Citation,
                form.PublishedDate,
                autoApprove,
                form.ChunkSentences,
                form.ChunkOverlap,
                cancellationToken);
            return StatusCode(code, body);
        }

        [HttpDelete("sources/{sourceId:guid}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteSource(Guid sourceId, CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.DeleteSourceAsync(sourceId, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpGet("facts")]
        public async Task<IActionResult> ListFacts(
            [FromQuery] string? topic,
            [FromQuery] string? status,
            [FromQuery] Guid? sourceId,
            [FromQuery] string? q,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            var (code, body) = await _knowledgeBaseService.ListFactsAsync(
                topic, status, sourceId, q, page, pageSize, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpPatch("facts/{factId:guid}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateFact(
            Guid factId,
            [FromBody] UpdateFactRequest request,
            CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.UpdateFactAsync(factId, request, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpPatch("facts/{factId:guid}/status")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateFactStatus(
            Guid factId,
            [FromBody] UpdateFactStatusRequest request,
            CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.UpdateFactStatusAsync(factId, request, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpPost("facts/batch-status")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> BatchUpdateFactStatus(
            [FromBody] BatchUpdateFactStatusRequest request,
            CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.BatchUpdateFactStatusAsync(request, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpDelete("facts/{factId:guid}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteFact(Guid factId, CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.DeleteFactAsync(factId, cancellationToken);
            return StatusCode(code, body);
        }
    }
}

