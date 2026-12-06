using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.DTOs.Competition.Team;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Competition.Interfaces;
using SystemService.DAL.Repositories.Identity.Interfaces;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public class CompetitionTeamService : ICompetitionTeamService
    {
        private readonly SystemService.BLL.Services.Terms.ITermsService? _terms;
        private readonly ICompetitionTeamRepository _teamRepository;
        private readonly ICompetitionRepository _competitionRepository;
        private readonly ICompetitionRegistrationRepository _registrationRepository;
        private readonly IUserRepository _userRepository;
        private readonly INotificationService? _notifications;
        private readonly ICompetitionRealtimeNotifier? _notifier;

        public CompetitionTeamService(
            ICompetitionTeamRepository teamRepository,
            ICompetitionRepository competitionRepository,
            ICompetitionRegistrationRepository registrationRepository,
            IUserRepository userRepository,
            INotificationService? notifications = null,
            SystemService.BLL.Services.Terms.ITermsService? terms = null,
            ICompetitionRealtimeNotifier? notifier = null)
        {
            _terms = terms;
            _notifications = notifications;
            _notifier = notifier;
            _teamRepository = teamRepository;
            _competitionRepository = competitionRepository;
            _registrationRepository = registrationRepository;
            _userRepository = userRepository;
        }

        public async Task<ApiResponse<CompetitionTeamResponse>> CreateTeamAsync(int competitionId, int captainUserId, CreateCompetitionTeamRequest request, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.TeamName))
            {
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("TeamName is required.");
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
            {
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Competition not found.");
            }

            if (competition.CompetitionType != "TEAM")
            {
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Teams can only be created for TEAM competitions.");
            }

            if (!await CanChangeRosterAsync(competition, cancellationToken))
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Team registration is closed or the bracket already exists.", CompetitionErrorCodes.Conflict);

            if (_terms != null && !await _terms.HasAcceptedParticipantTermsAsync(captainUserId, competitionId, cancellationToken))
                return ApiResponse<CompetitionTeamResponse>.FailureWithCode("Hãy đọc và đồng ý Quy định dành cho thí sinh trước khi tham gia giải này.", SystemService.BLL.Services.Terms.TermsErrorCodes.ParticipantTermsRequired, CompetitionErrorCodes.Conflict);


            if (competition.MaxParticipants.HasValue && competition.MaxParticipants.Value % 2 != 0)
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("TEAM MaxParticipants must be even.");

            if (await _competitionRepository.IsStaffAsync(competitionId, captainUserId, cancellationToken))
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("The organizer and the judges of a competition cannot take part in it.", CompetitionErrorCodes.Conflict);

            bool isAlreadyInTeam = await _teamRepository.IsUserCaptainOrMemberInCompetitionAsync(competitionId, captainUserId, cancellationToken);
            if (isAlreadyInTeam)
            {
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("User is already a captain or member of an active team in this competition.");
            }

            if (competition.MaxParticipants.HasValue)
            {
                int maxTeams = competition.MaxParticipants.Value / 2;
                int activeTeams = await _teamRepository.GetActiveTeamCountAsync(competitionId, cancellationToken);
                if (activeTeams >= maxTeams)
                {
                    return ApiResponse<CompetitionTeamResponse>.FailureResponse("Competition has reached maximum team capacity.");
                }
            }

            var teamNameTrimmed = request.TeamName.Trim();
            bool nameExists = await _teamRepository.IsTeamNameExistsAsync(competitionId, teamNameTrimmed, cancellationToken);
            if (nameExists)
            {
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Team name already exists in this competition.");
            }

            var team = new CompetitionTeam
            {
                CompetitionId = competitionId,
                TeamName = teamNameTrimmed,
                CaptainUserId = captainUserId,
                Status = CompetitionTeamStatuses.Forming, // the captain submits the registration once the teammate has joined
                CreatedAt = DateTime.UtcNow
            };

            await _teamRepository.AddTeamAsync(team, cancellationToken);

            var response = MapToResponse(team);
            return ApiResponse<CompetitionTeamResponse>.SuccessResponse(response, "Team created successfully.");
        }

        public async Task<ApiResponse<List<CompetitionTeamResponse>>> GetListAsync(int competitionId, CancellationToken cancellationToken = default)
        {
            var teams = await _teamRepository.GetListByCompetitionAsync(competitionId, cancellationToken);
            var result = teams.Select(MapToResponse).ToList();
            return ApiResponse<List<CompetitionTeamResponse>>.SuccessResponse(result);
        }

        public async Task<ApiResponse<CompetitionTeamDetailResponse>> GetByIdAsync(int competitionId, int teamId, CancellationToken cancellationToken = default)
        {
            var team = await _teamRepository.GetWithMembersAsync(teamId, cancellationToken);
            if (team == null || team.CompetitionId != competitionId)
            {
                return ApiResponse<CompetitionTeamDetailResponse>.FailureResponse("Team not found for the specified competition.");
            }

            var response = new CompetitionTeamDetailResponse
            {
                TeamId = team.TeamId,
                CompetitionId = team.CompetitionId,
                TeamName = team.TeamName,
                CaptainUserId = team.CaptainUserId,
                CaptainName = team.Captain?.FullName ?? string.Empty,
                CaptainUserCode = team.Captain?.UserCode,
                Status = team.Status,
                CreatedAt = team.CreatedAt,
                Members = team.TeamMembers.Select(tm => new CompetitionTeamMemberResponse
                {
                    TeamMemberId = tm.TeamMemberId,
                    UserId = tm.UserId,
                    UserCode = tm.User?.UserCode,
                    FullName = tm.User?.FullName ?? string.Empty,
                    Email = tm.User?.Email ?? string.Empty,
                    AvatarUrl = tm.User?.AvatarUrl,
                    JoinedAt = tm.JoinedAt
                }).ToList()
            };

            return ApiResponse<CompetitionTeamDetailResponse>.SuccessResponse(response);
        }

        public async Task<ApiResponse<object>> LeaveTeamAsync(int competitionId, int teamId, int userId, CancellationToken cancellationToken = default)
        {
            var team = await _teamRepository.GetByIdAsync(teamId, cancellationToken);
            if (team == null || team.CompetitionId != competitionId)
            {
                return ApiResponse<object>.FailureResponse("Team not found for the specified competition.");
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null || !await CanChangeRosterAsync(competition, cancellationToken))
                return ApiResponse<object>.FailureResponse("Team roster cannot change now.", CompetitionErrorCodes.Conflict);

            if (team.CaptainUserId == userId)
            {
                return ApiResponse<object>.FailureResponse("Team captain cannot leave the team.");
            }

            var member = await _teamRepository.GetTeamMemberAsync(teamId, userId, cancellationToken);
            if (member == null)
            {
                return ApiResponse<object>.FailureResponse("User is not a member of this team.");
            }

            await _teamRepository.RemoveMemberAsync(member, cancellationToken);
            await BackToFormingAsync(team, cancellationToken);
            if (_notifications != null)
            {
                var memberName = (await _userRepository.GetByIdAsync(userId, cancellationToken))?.FullName;
                await _notifications.NotifyAsync(team.CaptainUserId,
                    Notices.TeamMemberLeft(competitionId, teamId, team.TeamName, memberName), cancellationToken);
            }
            return ApiResponse<object>.SuccessResponse(new { }, "Left team successfully.");
        }

        public async Task<ApiResponse<object>> RemoveMemberAsync(int competitionId, int teamId, int targetUserId, int currentUserId, CancellationToken cancellationToken = default)
        {
            var team = await _teamRepository.GetByIdAsync(teamId, cancellationToken);
            if (team == null || team.CompetitionId != competitionId)
            {
                return ApiResponse<object>.FailureResponse("Team not found for the specified competition.");
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null || !await CanChangeRosterAsync(competition, cancellationToken))
                return ApiResponse<object>.FailureResponse("Team roster cannot change now.", CompetitionErrorCodes.Conflict);

            if (team.CaptainUserId != currentUserId)
            {
                return ApiResponse<object>.FailureResponse("Only the team captain can remove members.");
            }

            if (targetUserId == team.CaptainUserId)
            {
                return ApiResponse<object>.FailureResponse("Captain cannot kick themselves.");
            }

            var member = await _teamRepository.GetTeamMemberAsync(teamId, targetUserId, cancellationToken);
            if (member == null)
            {
                return ApiResponse<object>.FailureResponse("Team member record not found.");
            }

            await _teamRepository.RemoveMemberAsync(member, cancellationToken);
            await BackToFormingAsync(team, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(targetUserId, Notices.TeamMemberRemoved(competitionId, teamId, team.TeamName), cancellationToken);
            return ApiResponse<object>.SuccessResponse(new { }, "Member removed from team successfully.");
        }

        public async Task<ApiResponse<object>> WithdrawTeamAsync(int competitionId, int teamId, int currentUserId, CancellationToken cancellationToken = default)
        {
            var team = await _teamRepository.GetByIdAsync(teamId, cancellationToken);
            if (team == null || team.CompetitionId != competitionId)
            {
                return ApiResponse<object>.FailureResponse("Team not found for the specified competition.");
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null || !await CanChangeRosterAsync(competition, cancellationToken))
                return ApiResponse<object>.FailureResponse("Team roster cannot change now.", CompetitionErrorCodes.Conflict);

            if (team.CaptainUserId != currentUserId)
            {
                return ApiResponse<object>.FailureResponse("Only the team captain can withdraw the team.");
            }

            team.Status = "Withdrawn";
            await _teamRepository.UpdateTeamAsync(team, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyTeamAsync(teamId, Notices.TeamWithdrawn(competitionId, teamId, team.TeamName, competition.Title),
                    cancellationToken, exceptUserId: currentUserId);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { teamId, action = "team_withdrawn" }, cancellationToken);

            return ApiResponse<object>.SuccessResponse(new { }, "Team withdrawn successfully.");
        }

        /// <summary>The captain sends the team's registration to the organizer. The roster must be full (captain + 1 teammate).</summary>
        public async Task<ApiResponse<CompetitionTeamResponse>> SubmitRegistrationAsync(int competitionId, int teamId, int captainUserId, CancellationToken cancellationToken = default)
        {
            var team = await _teamRepository.GetByIdAsync(teamId, cancellationToken);
            if (team == null || team.CompetitionId != competitionId)
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Team not found for the specified competition.", CompetitionErrorCodes.NotFound);
            if (team.CaptainUserId != captainUserId)
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Chỉ đội trưởng mới được gửi đơn đăng ký.", CompetitionErrorCodes.Forbidden);

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null || !await CanChangeRosterAsync(competition, cancellationToken))
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Team registration is closed or the bracket already exists.", CompetitionErrorCodes.Conflict);

            if (team.Status == CompetitionTeamStatuses.Pending)
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Đơn đăng ký của đội đang chờ ban tổ chức duyệt.", CompetitionErrorCodes.Conflict);
            if (!CompetitionTeamStatuses.Editable.Contains(team.Status))
                return ApiResponse<CompetitionTeamResponse>.FailureResponse($"Không thể gửi đơn khi đội đang ở trạng thái {team.Status}.", CompetitionErrorCodes.Conflict);

            if (await _teamRepository.GetTeamMemberCountAsync(teamId, cancellationToken) != 1)
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Đội cần đủ 2 người (đội trưởng và 1 đồng đội) trước khi gửi đơn đăng ký.", CompetitionErrorCodes.Conflict);

            team.Status = CompetitionTeamStatuses.Pending;
            await _teamRepository.UpdateTeamAsync(team, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(competition.CreatedBy,
                    Notices.TeamRegistrationSubmitted(competitionId, teamId, team.TeamName, competition.Title), cancellationToken);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { teamId, action = "team_submitted" }, cancellationToken);
            return ApiResponse<CompetitionTeamResponse>.SuccessResponse(MapToResponse(team), "Đã gửi đơn đăng ký, chờ ban tổ chức duyệt.");
        }

        /// <summary>The competition creator approves a submitted team: it takes part in the bracket.</summary>
        public async Task<ApiResponse<CompetitionTeamResponse>> ApproveTeamAsync(int competitionId, int teamId, int reviewerUserId, CancellationToken cancellationToken = default)
        {
            var (team, competition, error) = await LoadForReviewAsync(competitionId, teamId, reviewerUserId, cancellationToken);
            if (error != null) return error;

            if (await _teamRepository.GetTeamMemberCountAsync(teamId, cancellationToken) != 1)
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("The team no longer has exactly 2 players.", CompetitionErrorCodes.Conflict);
            if (competition!.MaxParticipants.HasValue
                && await _teamRepository.GetActiveTeamCountAsync(competitionId, cancellationToken) >= competition.MaxParticipants.Value / 2)
                return ApiResponse<CompetitionTeamResponse>.FailureResponse("Competition has reached maximum team capacity.", CompetitionErrorCodes.Conflict);

            team!.Status = CompetitionTeamStatuses.Active;
            await _teamRepository.UpdateTeamAsync(team, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyTeamAsync(teamId, Notices.TeamApproved(competitionId, teamId, team.TeamName, competition.Title), cancellationToken);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { teamId, action = "team_approved" }, cancellationToken);
            return ApiResponse<CompetitionTeamResponse>.SuccessResponse(MapToResponse(team), "Team approved.");
        }

        /// <summary>The competition creator turns a submitted team down; the captain may change the roster and submit again.</summary>
        public async Task<ApiResponse<CompetitionTeamResponse>> RejectTeamAsync(int competitionId, int teamId, int reviewerUserId, CancellationToken cancellationToken = default)
        {
            var (team, competition, error) = await LoadForReviewAsync(competitionId, teamId, reviewerUserId, cancellationToken);
            if (error != null) return error;

            team!.Status = CompetitionTeamStatuses.Rejected;
            await _teamRepository.UpdateTeamAsync(team, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyTeamAsync(teamId, Notices.TeamRejected(competitionId, teamId, team.TeamName, competition!.Title), cancellationToken);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { teamId, action = "team_rejected" }, cancellationToken);
            return ApiResponse<CompetitionTeamResponse>.SuccessResponse(MapToResponse(team), "Team rejected.");
        }

        private async Task<(CompetitionTeam? Team, SystemService.DAL.Entities.Competition.Competition? Competition, ApiResponse<CompetitionTeamResponse>? Error)> LoadForReviewAsync(
            int competitionId, int teamId, int reviewerUserId, CancellationToken cancellationToken)
        {
            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
                return (null, null, ApiResponse<CompetitionTeamResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound));
            if (competition.CreatedBy != reviewerUserId)
                return (null, null, ApiResponse<CompetitionTeamResponse>.FailureResponse("Only the competition creator may review team registrations.", CompetitionErrorCodes.Forbidden));

            var team = await _teamRepository.GetByIdAsync(teamId, cancellationToken);
            if (team == null || team.CompetitionId != competitionId)
                return (null, null, ApiResponse<CompetitionTeamResponse>.FailureResponse("Team not found for the specified competition.", CompetitionErrorCodes.NotFound));
            if (team.Status != CompetitionTeamStatuses.Pending)
                return (null, null, ApiResponse<CompetitionTeamResponse>.FailureResponse("Only a submitted (Pending) team can be reviewed.", CompetitionErrorCodes.Conflict));
            if (!await CanChangeRosterAsync(competition, cancellationToken))
                return (null, null, ApiResponse<CompetitionTeamResponse>.FailureResponse("The bracket already exists.", CompetitionErrorCodes.Conflict));
            return (team, competition, null);
        }

        /// <summary>A submitted or approved team that loses its teammate has to be completed and submitted again.</summary>
        private async Task BackToFormingAsync(CompetitionTeam team, CancellationToken cancellationToken)
        {
            if (team.Status is CompetitionTeamStatuses.Pending or CompetitionTeamStatuses.Active)
            {
                team.Status = CompetitionTeamStatuses.Forming;
                await _teamRepository.UpdateTeamAsync(team, cancellationToken);
            }
        }

        private async Task<bool> CanChangeRosterAsync(SystemService.DAL.Entities.Competition.Competition competition, CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;
            return competition.Status == "OpenRegistration"
                && !competition.IsBlocked
                && now >= competition.RegistrationStart && now < competition.RegistrationEnd
                && (await _competitionRepository.GetRoundsWithMatchesAsync(competition.CompetitionId, cancellationToken)).Count == 0;
        }

        private static CompetitionTeamResponse MapToResponse(CompetitionTeam t)
        {
            return new CompetitionTeamResponse
            {
                TeamId = t.TeamId,
                CompetitionId = t.CompetitionId,
                TeamName = t.TeamName,
                CaptainUserId = t.CaptainUserId,
                Status = t.Status,
                CreatedAt = t.CreatedAt
            };
        }
    }
}
