using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Interfaces;

namespace SystemService.Controllers.Debate
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class DebateController : ControllerBase
    {
        private readonly IDebateService _debateService;

        public DebateController(IDebateService debateService)
        {
            _debateService = debateService;
        }

        [HttpPost("ai-practice")]
        public async Task<IActionResult> CreateAiPracticeSession(
            [FromBody] CreateAiPracticeSessionRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.CreateAiPracticeSessionAsync(userId.Value, request, cancellationToken);
            if (!result.Success)
            {
                return MapPaidFailure(result);
            }
            return Ok(result);
        }

        [HttpPost("p2p")]
        public async Task<IActionResult> CreateP2pSession(
            [FromBody] CreateP2pSessionRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.CreateP2pSessionAsync(userId.Value, request, cancellationToken);
            if (!result.Success)
            {
                return MapPaidFailure(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/join")]
        public async Task<IActionResult> JoinP2pSession(
            int sessionId, [FromBody] JoinSessionRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.JoinP2pSessionAsync(userId.Value, sessionId, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("join-by-code/{roomCode}")]
        public async Task<IActionResult> JoinP2pSessionByCode(
            string roomCode, [FromBody] JoinSessionRequest? request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.JoinP2pSessionByCodeAsync(
                userId.Value, roomCode, request ?? new JoinSessionRequest(), cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("2v2")]
        public async Task<IActionResult> Create2v2Session(
            [FromBody] Create2v2SessionRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.Create2v2SessionAsync(userId.Value, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/join-2v2")]
        public async Task<IActionResult> Join2v2Session(
            int sessionId, [FromBody] Join2v2SessionRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.Join2v2SessionAsync(userId.Value, sessionId, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("join-2v2-by-code/{roomCode}")]
        public async Task<IActionResult> Join2v2SessionByCode(
            string roomCode, [FromBody] Join2v2SessionRequest? request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.Join2v2SessionByCodeAsync(
                userId.Value, roomCode, request ?? new Join2v2SessionRequest(), cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpGet("{sessionId:int}")]
        public async Task<IActionResult> GetSessionDetails(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId() ?? 0;
            var result = await _debateService.GetSessionDetailsAsync(userId, sessionId, cancellationToken);
            if (!result.Success)
            {
                return (result.Errors as ApiErrorDetail)?.Code switch
                {
                    DebateErrorCodes.NotParticipant => StatusCode(StatusCodes.Status403Forbidden, result),
                    // Body: Errors = { code, competitionId, matchId, matchStatus, hasResult } for the "Xem kết quả" button
                    DebateErrorCodes.CompetitionMatchEnded => Conflict(result),
                    _ => NotFound(result)
                };
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/arguments")]
        public async Task<IActionResult> SubmitArgument(
            int sessionId, [FromBody] SubmitArgumentRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.SubmitArgumentAsync(userId.Value, sessionId, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/ai-arguments")]
        public async Task<IActionResult> SubmitAiArgument(
            int sessionId, [FromBody] SubmitAiArgumentRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.SubmitAiArgumentAsync(userId.Value, sessionId, request, cancellationToken);
            if (!result.Success)
            {
                return MapTurnFailure(result);
            }
            return Ok(result);
        }

        [HttpGet("{sessionId:int}/transcript")]
        public async Task<IActionResult> GetTranscript(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId() ?? 0;
            var result = await _debateService.GetTranscriptAsync(userId, sessionId, cancellationToken);
            if (!result.Success)
            {
                return (result.Errors as ApiErrorDetail)?.Code == DebateErrorCodes.NotParticipant ? StatusCode(StatusCodes.Status403Forbidden, result) : NotFound(result);
            }
            return Ok(result);
        }


        [HttpGet("my-history")]
        public async Task<IActionResult> GetUserHistory(CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.GetUserHistoryAsync(userId.Value, cancellationToken);
            return Ok(result);
        }

        [HttpGet("public-rooms")]
        public async Task<IActionResult> GetPublicRooms([FromQuery] string? mode = null, CancellationToken cancellationToken = default)
        {
            var result = await _debateService.GetPublicRoomsAsync(mode, cancellationToken);
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/switch-side")]
        public async Task<IActionResult> SwitchSide(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.SwitchSideAsync(userId.Value, sessionId, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/swap-request")]
        public async Task<IActionResult> SendSwapSideRequest(
            int sessionId, [FromBody] SendSwapSideRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.SendSwapSideRequestAsync(userId.Value, sessionId, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/swap-response")]
        public async Task<IActionResult> RespondSwapSideRequest(
            int sessionId, [FromBody] RespondSwapSideRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.RespondSwapSideRequestAsync(userId.Value, sessionId, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpGet("{sessionId:int}/swap-requests")]
        public async Task<IActionResult> GetPendingSwapRequests(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.GetPendingSwapRequestsAsync(userId.Value, sessionId, cancellationToken);
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/start")]
        public async Task<IActionResult> StartDebateSession(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.StartDebateSessionAsync(userId.Value, sessionId, cancellationToken);
            if (!result.Success)
            {
                return MapPaidFailure(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/skip-preparation")]
        public async Task<IActionResult> SkipPreparation(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.SkipPreparationAsync(userId.Value, sessionId, cancellationToken);
            if (!result.Success)
            {
                return MapTurnFailure(result);
            }
            return Ok(result);
        }

        // AI practice: the AI has finished reading its speech aloud, the preparation minute counts from now
        [HttpPost("{sessionId:int}/restart-preparation")]
        public async Task<IActionResult> RestartPreparation(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.RestartPreparationAsync(userId.Value, sessionId, cancellationToken);
            if (!result.Success)
            {
                return MapTurnFailure(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/leave")]
        public async Task<IActionResult> LeaveSession(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.LeaveSessionAsync(userId.Value, sessionId, cancellationToken);
            if (!result.Success)
            {
                return MapTurnFailure(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/rejoin")]
        public async Task<IActionResult> RejoinSession(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.RejoinSessionAsync(userId.Value, sessionId, cancellationToken);
            if (!result.Success)
            {
                return MapTurnFailure(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/kick")]
        public async Task<IActionResult> KickParticipant(
            int sessionId,
            [FromBody] KickParticipantRequest request,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.KickParticipantAsync(userId.Value, sessionId, request, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/evaluate")]
        public async Task<IActionResult> EvaluateSession(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.EvaluateSessionAsync(userId.Value, sessionId, cancellationToken);
            if (!result.Success)
            {
                return IsResultHidden(result) ? StatusCode(StatusCodes.Status403Forbidden, result) : BadRequest(result);
            }
            return Ok(result);
        }

        [HttpGet("{sessionId:int}/evaluation")]
        public async Task<IActionResult> GetSessionEvaluation(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId() ?? 0;
            var result = await _debateService.GetSessionEvaluationAsync(userId, sessionId, cancellationToken);
            if (!result.Success)
            {
                return IsResultHidden(result) ? StatusCode(StatusCodes.Status403Forbidden, result) : NotFound(result);
            }
            return Ok(result);
        }

        [HttpPost("{sessionId:int}/arguments/{argumentId:int}/evaluate")]
        public async Task<IActionResult> EvaluateArgument(int sessionId, int argumentId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (userId == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _debateService.EvaluateArgumentAsync(userId.Value, sessionId, argumentId, cancellationToken);
            if (!result.Success)
            {
                return IsResultHidden(result) ? StatusCode(StatusCodes.Status403Forbidden, result) : BadRequest(result);
            }
            return Ok(result);
        }

        #region Private Helpers

        private int? GetCurrentUserId()
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (int.TryParse(userIdClaim, out int userId))
            {
                return userId;
            }
            return null;
        }

        // A missing pass or credit goes out with its numbers in Data, whatever the response type was.
        private IActionResult MapPaidFailure<T>(ApiResponse<T> result)
        {
            if (result.Errors is InsufficientDebatePassesErrorDetail insufficientPasses)
            {
                return BadRequest(new ApiResponse<InsufficientDebatePassesData>
                {
                    Success = false,
                    Code = InsufficientDebatePassesErrorDetail.ErrorCode,
                    Message = result.Message,
                    Data = new InsufficientDebatePassesData
                    {
                        RequiredPasses = insufficientPasses.RequiredPasses,
                        CurrentPasses = insufficientPasses.CurrentPasses,
                        MissingPasses = insufficientPasses.MissingPasses
                    },
                    Errors = insufficientPasses
                });
            }
            if (result.Errors is InsufficientCreditsErrorDetail insufficient)
            {
                return BadRequest(new ApiResponse<InsufficientCreditsData>
                {
                    Success = false,
                    Code = InsufficientCreditsErrorDetail.ErrorCode,
                    Message = result.Message,
                    Data = new InsufficientCreditsData
                    {
                        RequiredCredits = insufficient.RequiredCredits,
                        CurrentCredits = insufficient.CurrentCredits,
                        MissingCredits = insufficient.MissingCredits
                    },
                    Errors = insufficient
                });
            }
            return BadRequest(result);
        }

        private static bool IsResultHidden<T>(ApiResponse<T> result)
            => (result.Errors as ApiErrorDetail)?.Code is DebateErrorCodes.CompetitionResultHidden or DebateErrorCodes.NotParticipant;

        private IActionResult MapTurnFailure<T>(ApiResponse<T> result)
        {
            var code = (result.Errors as ApiErrorDetail)?.Code;
            return code switch
            {
                DebateErrorCodes.SessionNotFound => NotFound(result),
                DebateErrorCodes.NotParticipant => StatusCode(StatusCodes.Status403Forbidden, result),
                DebateErrorCodes.TurnOutOfOrder
                    or DebateErrorCodes.SessionNotInProgress
                    or DebateErrorCodes.SessionCompleted
                    or DebateErrorCodes.SessionCancelled
                    or DebateErrorCodes.SessionPaused
                    or DebateErrorCodes.ConcurrentSubmission
                    or DebateErrorCodes.PreparationInProgress => Conflict(result),
                _ => BadRequest(result)
            };
        }

        #endregion
    }
}
