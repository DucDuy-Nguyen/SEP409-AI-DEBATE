using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.DTOs.Competition.Registration;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Competition.Interfaces;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public class CompetitionRegistrationService : ICompetitionRegistrationService
    {
        private readonly SystemService.BLL.Services.Terms.ITermsService? _terms;
        private readonly ICompetitionRegistrationRepository _registrationRepository;
        private readonly ICompetitionRepository _competitionRepository;
        private readonly INotificationService? _notifications;
        private readonly ICompetitionRealtimeNotifier? _notifier;

        public CompetitionRegistrationService(
            ICompetitionRegistrationRepository registrationRepository,
            ICompetitionRepository competitionRepository,
            INotificationService? notifications = null,
            SystemService.BLL.Services.Terms.ITermsService? terms = null,
            ICompetitionRealtimeNotifier? notifier = null)
        {
            _terms = terms;
            _registrationRepository = registrationRepository;
            _competitionRepository = competitionRepository;
            _notifications = notifications;
            _notifier = notifier;
        }

        public async Task<ApiResponse<CompetitionRegistrationResponse>> RegisterAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default)
        {
            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Competition not found.");
            }

            if (competition.CompetitionType != "INDIVIDUAL")
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Individual registration is only allowed for INDIVIDUAL competitions.");
            }

            if (competition.IsBlocked)
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Giải đấu đang bị quản trị viên tạm khóa.", CompetitionErrorCodes.Conflict);
            }

            if (competition.Status != "OpenRegistration")
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration is not open for this competition.");
            }

            if (_terms != null && !await _terms.HasAcceptedParticipantTermsAsync(currentUserId, competitionId, cancellationToken))
                return ApiResponse<CompetitionRegistrationResponse>.FailureWithCode("Hãy đọc và đồng ý Quy định dành cho thí sinh trước khi tham gia giải này.", SystemService.BLL.Services.Terms.TermsErrorCodes.ParticipantTermsRequired, CompetitionErrorCodes.Conflict);

            var now = DateTime.UtcNow;
            if (now < competition.RegistrationStart || now >= competition.RegistrationEnd)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration is outside its scheduled window.", CompetitionErrorCodes.Conflict);

            if ((await _competitionRepository.GetRoundsWithMatchesAsync(competitionId, cancellationToken)).Count > 0)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration is closed after bracket creation.", CompetitionErrorCodes.Conflict);

            if (await _competitionRepository.IsStaffAsync(competitionId, currentUserId, cancellationToken))
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("The organizer and the judges of a competition cannot take part in it.", CompetitionErrorCodes.Conflict);

            var existing = await _registrationRepository.GetByCompetitionAndUserAsync(competitionId, currentUserId, cancellationToken);
            if (existing != null && existing.Status != "Rejected" && existing.Status != "Cancelled")
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("User has already registered for this competition.");
            }

            if (existing != null)
            {
                existing.Status = "Pending";
                existing.Note = null;
                existing.ReviewedBy = null;
                existing.ReviewedAt = null;
                existing.RegisteredAt = now;
                await _registrationRepository.UpdateAsync(existing, cancellationToken);
                if (_notifications != null)
                    await _notifications.NotifyAsync(competition.CreatedBy,
                        Notices.RegistrationReceived(competitionId, competition.Title, existing.User?.FullName), cancellationToken);
                if (_notifier != null)
                    await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { action = "registered" }, cancellationToken);
                return ApiResponse<CompetitionRegistrationResponse>.SuccessResponse(MapToResponse(existing), "Registration resubmitted successfully.");
            }

            var registration = new CompetitionRegistration
            {
                CompetitionId = competitionId,
                UserId = currentUserId,
                Status = "Pending",
                RegisteredAt = DateTime.UtcNow
            };

            await _registrationRepository.AddAsync(registration, cancellationToken);

            var loaded = await _registrationRepository.GetByIdAsync(registration.RegistrationId, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(competition.CreatedBy,
                    Notices.RegistrationReceived(competitionId, competition.Title, loaded?.User?.FullName), cancellationToken);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { action = "registered" }, cancellationToken);
            var response = MapToResponse(loaded ?? registration);
            return ApiResponse<CompetitionRegistrationResponse>.SuccessResponse(response, "Registration submitted successfully.");
        }

        public async Task<ApiResponse<List<CompetitionRegistrationResponse>>> GetListAsync(int competitionId, string? status, CancellationToken cancellationToken = default)
        {
            var list = await _registrationRepository.GetListByCompetitionAsync(competitionId, status, cancellationToken);
            var result = list.Select(MapToResponse).ToList();
            return ApiResponse<List<CompetitionRegistrationResponse>>.SuccessResponse(result);
        }

        public async Task<ApiResponse<CompetitionRegistrationResponse>> GetByIdAsync(int competitionId, long registrationId, CancellationToken cancellationToken = default)
        {
            var registration = await _registrationRepository.GetByIdAsync(registrationId, cancellationToken);
            if (registration == null || registration.CompetitionId != competitionId)
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration not found for the specified competition.", CompetitionErrorCodes.NotFound);
            }

            return ApiResponse<CompetitionRegistrationResponse>.SuccessResponse(MapToResponse(registration));
        }

        public async Task<ApiResponse<CompetitionRegistrationResponse>> ApproveAsync(int competitionId, long registrationId, int reviewerUserId, CancellationToken cancellationToken = default)
        {
            var registration = await _registrationRepository.GetByIdAsync(registrationId, cancellationToken);
            if (registration == null || registration.CompetitionId != competitionId)
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration not found for the specified competition.", CompetitionErrorCodes.NotFound);
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != reviewerUserId)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Only the competition creator may review registrations.", CompetitionErrorCodes.Forbidden);
            if (DateTime.UtcNow >= competition.RegistrationEnd || competition.Status != "OpenRegistration")
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration approvals are closed.", CompetitionErrorCodes.Conflict);
            if ((await _competitionRepository.GetRoundsWithMatchesAsync(competitionId, cancellationToken)).Count > 0)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registrations cannot change after bracket creation.", CompetitionErrorCodes.Conflict);

            if (registration.Status != "Pending")
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Only Pending registrations can be approved.");
            }

            if (competition != null && competition.CompetitionType == "INDIVIDUAL" && competition.MaxParticipants.HasValue)
            {
                int approvedCount = await _registrationRepository.GetApprovedCountAsync(competitionId, cancellationToken);
                if (approvedCount >= competition.MaxParticipants.Value)
                {
                    return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Competition has reached maximum participant capacity.");
                }
            }

            registration.Status = "Approved";
            registration.ReviewedBy = reviewerUserId;
            registration.ReviewedAt = DateTime.UtcNow;

            await _registrationRepository.UpdateAsync(registration, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(registration.UserId, Notices.RegistrationApproved(competitionId, competition!.Title), cancellationToken);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { action = "approved" }, cancellationToken);
            return ApiResponse<CompetitionRegistrationResponse>.SuccessResponse(MapToResponse(registration), "Registration approved successfully.");
        }

        public async Task<ApiResponse<CompetitionRegistrationResponse>> RejectAsync(int competitionId, long registrationId, int reviewerUserId, RejectRegistrationRequest request, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Reason is required.");
            }

            var registration = await _registrationRepository.GetByIdAsync(registrationId, cancellationToken);
            if (registration == null || registration.CompetitionId != competitionId)
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration not found for the specified competition.", CompetitionErrorCodes.NotFound);
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != reviewerUserId)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Only the competition creator may review registrations.", CompetitionErrorCodes.Forbidden);
            if (DateTime.UtcNow >= competition.RegistrationEnd || competition.Status != "OpenRegistration")
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration review is closed.", CompetitionErrorCodes.Conflict);
            if ((await _competitionRepository.GetRoundsWithMatchesAsync(competitionId, cancellationToken)).Count > 0)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registrations cannot change after bracket creation.", CompetitionErrorCodes.Conflict);

            if (registration.Status != "Pending")
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Only Pending registrations can be rejected.");
            }

            registration.Status = "Rejected";
            registration.Note = request.Reason.Trim();
            registration.ReviewedBy = reviewerUserId;
            registration.ReviewedAt = DateTime.UtcNow;

            await _registrationRepository.UpdateAsync(registration, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(registration.UserId,
                    Notices.RegistrationRejected(competitionId, competition.Title, registration.Note), cancellationToken);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { action = "rejected" }, cancellationToken);
            return ApiResponse<CompetitionRegistrationResponse>.SuccessResponse(MapToResponse(registration), "Registration rejected successfully.");
        }

        public async Task<ApiResponse<object>> CancelMyRegistrationAsync(int competitionId, int currentUserId, CancelRegistrationRequest request, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return ApiResponse<object>.FailureResponse("Reason is required.");
            }

            var registration = await _registrationRepository.GetByCompetitionAndUserAsync(competitionId, currentUserId, cancellationToken);
            if (registration == null)
            {
                return ApiResponse<object>.FailureResponse("Registration not found.");
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null || DateTime.UtcNow >= competition.RegistrationEnd
                || (competition.Status != "OpenRegistration" && competition.Status != "RegistrationClosed"))
                return ApiResponse<object>.FailureResponse("Registration changes are closed.", CompetitionErrorCodes.Conflict);

            if ((await _competitionRepository.GetRoundsWithMatchesAsync(competitionId, cancellationToken)).Count > 0)
                return ApiResponse<object>.FailureResponse("Registrations cannot change after bracket creation.", CompetitionErrorCodes.Conflict);

            if (registration.Status != "Pending" && registration.Status != "Approved")
            {
                return ApiResponse<object>.FailureResponse("Only Pending or Approved registrations can be cancelled.");
            }

            bool wasApproved = (registration.Status == "Approved");

            registration.Status = "Cancelled";
            registration.Note = request.Reason.Trim();

            await _registrationRepository.UpdateAsync(registration, cancellationToken);

            // The organizer counted on an approved participant: tell them (a pending one simply leaves the review list)
            if (wasApproved && _notifications != null)
            {
                await _notifications.NotifyAsync(competition.CreatedBy,
                    Notices.RegistrationWithdrawn(competitionId, competition.Title, registration.User?.FullName, registration.Note), cancellationToken);
            }
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { action = "withdrawn" }, cancellationToken);

            return ApiResponse<object>.SuccessResponse(new { }, "Registration cancelled successfully.");
        }

        public async Task<ApiResponse<CompetitionRegistrationResponse>> RemoveParticipantAsync(int competitionId, long registrationId, int operatorUserId, UpdateRegistrationStatusRequest request, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Reason is required.");
            }

            var registration = await _registrationRepository.GetByIdAsync(registrationId, cancellationToken);
            if (registration == null || registration.CompetitionId != competitionId)
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Registration not found for the specified competition.", CompetitionErrorCodes.NotFound);
            }

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != operatorUserId)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Only the competition creator may remove participants.", CompetitionErrorCodes.Forbidden);
            // Same window as adding a participant by hand: any time before the bracket exists and the competition starts
            if (competition.Status is not ("Draft" or "OpenRegistration" or "RegistrationClosed"))
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Participants cannot be removed once the competition has started or ended.", CompetitionErrorCodes.Conflict);
            if ((await _competitionRepository.GetRoundsWithMatchesAsync(competitionId, cancellationToken)).Count > 0)
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Participants cannot change after bracket creation. Reset the bracket first.", CompetitionErrorCodes.Conflict);

            if (registration.Status != "Approved")
            {
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse("Only Approved registrations can be removed.", CompetitionErrorCodes.Conflict);
            }

            registration.Status = "Cancelled";
            registration.Note = request.Reason.Trim();
            registration.ReviewedBy = operatorUserId;
            registration.ReviewedAt = DateTime.UtcNow;

            await _registrationRepository.UpdateAsync(registration, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(registration.UserId,
                    Notices.RegistrationRemoved(competitionId, competition.Title, registration.Note), cancellationToken);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { action = "removed" }, cancellationToken);
            return ApiResponse<CompetitionRegistrationResponse>.SuccessResponse(MapToResponse(registration), "Participant removed successfully.");
        }

        private static CompetitionRegistrationResponse MapToResponse(CompetitionRegistration r)
        {
            return new CompetitionRegistrationResponse
            {
                RegistrationId = r.RegistrationId,
                CompetitionId = r.CompetitionId,
                UserId = r.UserId,
                UserName = r.User?.FullName ?? string.Empty,
                UserCode = r.User?.UserCode,
                UserEmail = r.User?.Email ?? string.Empty,
                Status = r.Status,
                Note = r.Note,
                RegisteredAt = r.RegisteredAt,
                ReviewedBy = r.ReviewedBy,
                ReviewedByName = r.Reviewer?.FullName,
                ReviewedAt = r.ReviewedAt
            };
        }
    }
}
