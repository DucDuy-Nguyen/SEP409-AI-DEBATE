using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity.Users;
using SystemService.BLL.Services.Identity;
using SystemService.BLL.Services.Identity.Interfaces;

namespace SystemService.Controllers.Identity
{
    [ApiController]
    [Route("api/[controller]")]
    public class UsersController : ControllerBase
    {
        private const long MaxAvatarUploadBytes = UserAvatars.MaxBytes + 1024 * 1024; // 50 MB + 1 MB multipart overhead
        private readonly IUserService _userService;

        public UsersController(IUserService userService)
        {
            _userService = userService;
        }

        public sealed class UploadAvatarForm
        {
            public IFormFile? File { get; set; }
        }

        [Authorize]
        [HttpGet("me")]
        public async Task<IActionResult> GetMyProfile(CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<UserProfileResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _userService.GetMyProfileAsync(userId, cancellationToken);
            if (!result.Success)
            {
                return NotFound(result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPut("me")]
        public async Task<IActionResult> UpdateMyProfile([FromBody] UpdateProfileRequest request, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<UserProfileResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _userService.UpdateMyProfileAsync(userId, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        /// <summary>
        /// Uploads/replaces the current authenticated user's avatar (JPEG/PNG/WebP up to 50 MB; FE optimizes to WebP <= 512x512).
        /// </summary>
        [Authorize]
        [HttpPut("me/avatar")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxAvatarUploadBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxAvatarUploadBytes)]
        public async Task<IActionResult> UploadMyAvatar([FromForm] UploadAvatarForm form, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<UserProfileResponse>.FailureResponse("Unauthorized access."));
            }

            if (form.File == null)
            {
                return BadRequest(ApiResponse<UserProfileResponse>.FailureResponse("Vui lòng chọn ảnh đại diện."));
            }

            await using var stream = form.File.OpenReadStream();
            var result = await _userService.UploadMyAvatarAsync(
                userId,
                form.File.ContentType,
                form.File.Length,
                stream,
                cancellationToken);

            return result.Success ? Ok(result) : BadRequest(result);
        }

        /// <summary>Removes the current authenticated user's avatar.</summary>
        [Authorize]
        [HttpDelete("me/avatar")]
        public async Task<IActionResult> DeleteMyAvatar(CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<UserProfileResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _userService.DeleteMyAvatarAsync(userId, cancellationToken);
            return result.Success ? Ok(result) : BadRequest(result);
        }

        /// <summary>
        /// Anonymous on purpose so &lt;img src&gt; tags render without a bearer token.
        /// Each upload generates a unique filename, so the response is safely cacheable.
        /// </summary>
        [AllowAnonymous]
        [HttpGet("{userId:int}/avatar/{fileName}")]
        public async Task<IActionResult> GetAvatar(int userId, string fileName, CancellationToken cancellationToken)
        {
            var opened = await _userService.OpenAvatarAsync(userId, fileName, cancellationToken);
            if (opened == null)
            {
                return NotFound();
            }

            Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(opened.Value.Stream, opened.Value.ContentType);
        }
    }
}
