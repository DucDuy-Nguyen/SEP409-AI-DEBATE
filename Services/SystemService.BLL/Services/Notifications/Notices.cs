using System;
using SystemService.BLL.DTOs.Notifications;

namespace SystemService.BLL.Services.Notifications
{
    /// <summary>Notification.Type values. The front end picks the icon and the action from them.</summary>
    public static class NotificationTypes
    {
        // Competitions and matches
        public const string CompetitionStarted = "COMPETITION_STARTED";
        public const string MatchReady = "COMPETITION_MATCH_READY";
        public const string MatchScheduled = "COMPETITION_MATCH_SCHEDULED";
        public const string MatchResult = "COMPETITION_MATCH_RESULT";
        public const string RegistrationApproved = "COMPETITION_REGISTRATION_APPROVED";
        public const string RegistrationRejected = "COMPETITION_REGISTRATION_REJECTED";
        public const string RegistrationRemoved = "COMPETITION_REGISTRATION_REMOVED";
        public const string ParticipantAdded = "COMPETITION_PARTICIPANT_ADDED";
        /// <summary>Organizer: a learner registered and waits for review.</summary>
        public const string RegistrationReceived = "COMPETITION_REGISTRATION_RECEIVED";
        /// <summary>Organizer: an approved participant cancelled their registration.</summary>
        public const string RegistrationWithdrawn = "COMPETITION_REGISTRATION_WITHDRAWN";

        // 2v2 teams
        public const string TeamInvitationReceived = "TEAM_INVITATION_RECEIVED";
        public const string TeamInvitationAccepted = "TEAM_INVITATION_ACCEPTED";
        public const string TeamInvitationDeclined = "TEAM_INVITATION_DECLINED";
        public const string TeamInvitationCancelled = "TEAM_INVITATION_CANCELLED";
        public const string TeamMemberLeft = "TEAM_MEMBER_LEFT";
        public const string TeamMemberRemoved = "TEAM_MEMBER_REMOVED";
        public const string TeamWithdrawn = "TEAM_WITHDRAWN";
        public const string TeamApproved = "TEAM_APPROVED";
        public const string TeamRejected = "TEAM_REJECTED";
        public const string TeamRemoved = "TEAM_REMOVED";
        /// <summary>Organizer: a team sent its registration.</summary>
        public const string TeamRegistrationSubmitted = "TEAM_REGISTRATION_SUBMITTED";

        // Wallet and packages
        public const string WalletToppedUp = "WALLET_TOPPED_UP";
        public const string PackagePurchased = "PACKAGE_PURCHASED";
        public const string DebatePassesGranted = "DEBATE_PASSES_GRANTED";
        public const string DebatePassRefunded = "DEBATE_PASS_REFUNDED";

        // Competition review
        /// <summary>Admins: an organizer submitted a competition for review.</summary>
        public const string CompetitionReviewSubmitted = "COMPETITION_REVIEW_SUBMITTED";
        public const string CompetitionApproved = "COMPETITION_APPROVED";
        public const string CompetitionReviewRejected = "COMPETITION_REVIEW_REJECTED";

        // Admin moderation (to the organizer)
        public const string CompetitionBlocked = "COMPETITION_BLOCKED";
        public const string CompetitionUnblocked = "COMPETITION_UNBLOCKED";
        public const string CompetitionHidden = "COMPETITION_HIDDEN";
        public const string CompetitionUnhidden = "COMPETITION_UNHIDDEN";
        public const string CompetitionTopicBlocked = "COMPETITION_TOPIC_BLOCKED";

        // 1v1 challenges & P2P rooms
        public const string ChallengeReceived = "CHALLENGE_RECEIVED";
        public const string ChallengeAccepted = "CHALLENGE_ACCEPTED";
        public const string ChallengeDeclined = "CHALLENGE_DECLINED";
        public const string ChallengeCancelled = "CHALLENGE_CANCELLED";
        public const string P2pRoomJoined = "P2P_ROOM_JOINED";
        public const string P2pRoomReady = "P2P_ROOM_READY";
        public const string P2pRoomCancelled = "P2P_ROOM_CANCELLED";
        public const string P2pPlayerLeft = "P2P_PLAYER_LEFT";
        public const string P2pTeammateLeft = "P2P_TEAMMATE_LEFT";
        public const string P2pOpponentLeft = "P2P_OPPONENT_LEFT";
        public const string P2pPlayerForfeited = "P2P_PLAYER_FORFEITED";

        // AI reports
        public const string AiReportReady = "AI_REPORT_READY";

        // Knowledge base (RAG)
        public const string KnowledgeBaseUpdated = "KNOWLEDGE_BASE_UPDATED";
        /// <summary>Organizer and judges: the AI scored a competition match, its result waits for review.</summary>
        public const string MatchAiReviewReady = "COMPETITION_MATCH_AI_REVIEW_READY";
        /// <summary>A user (or a JudgeOnly account) put on the judging panel of a competition.</summary>
        public const string CompetitionJudgeAdded = "COMPETITION_JUDGE_ADDED";
        /// <summary>A panel judge: assigned to judge a specific match.</summary>
        public const string CompetitionMatchJudgeAssigned = "COMPETITION_MATCH_JUDGE_ASSIGNED";

        // Tournament certificates
        /// <summary>Organizer: a tournament completed and is ready to issue certificates to participants.</summary>
        public const string CompetitionCertificatesReady = "COMPETITION_CERTIFICATES_READY";
        /// <summary>Learner: the organizer issued them a certificate.</summary>
        public const string CertificateIssued = "CERTIFICATE_ISSUED";
        /// <summary>Learner (holder) and organizer (issuer): an admin revoked a certificate.</summary>
        public const string CertificateRevoked = "CERTIFICATE_REVOKED";
    }

    /// <summary>The text of each notification (Vietnamese, as the app is) and the front-end path it opens.</summary>
    public static class Notices
    {
        /// <summary>Times are shown in Vietnam time (UTC+7, no daylight saving).</summary>
        private static string VnTime(DateTime utc)
            => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(7).ToString("HH:mm 'ngày' dd/MM/yyyy");

        /// <param name="tab">A tab of the learner competition page (?tab=): registration, teams, schedule…</param>
        private static string LearnerCompetition(int competitionId, string? tab = null)
            => tab == null ? $"/debater/competitions/{competitionId}" : $"/debater/competitions/{competitionId}?tab={tab}";

        /// <param name="tab">A tab of the organizer competition page (/:tab): registrations, teams…</param>
        private static string OrganizerCompetition(int competitionId, string? tab = null)
            => tab == null ? $"/organizer/competitions/{competitionId}" : $"/organizer/competitions/{competitionId}/{tab}";

        private const string LearnerPayments = "/debater/payments";

        // ---------------------------------------------------------------- competitions and matches

        public static NotificationMessage CompetitionStarted(int competitionId, string title) => new(
            NotificationTypes.CompetitionStarted,
            "Giải đấu đã bắt đầu",
            $"Giải \"{title}\" đã bắt đầu. Xem lịch thi đấu và trận của bạn.",
            LearnerCompetition(competitionId, "schedule"),
            new { competitionId });

        public static NotificationMessage MatchReady(int competitionId, int matchId, int debateSessionId, string? topicTitle) => new(
            NotificationTypes.MatchReady,
            "Trận đấu đã sẵn sàng",
            string.IsNullOrWhiteSpace(topicTitle)
                ? "Phòng thi đấu của bạn đã được mở. Vào phòng để bắt đầu."
                : $"Phòng thi đấu đã mở với chủ đề \"{topicTitle}\". Vào phòng để bắt đầu.",
            $"/debater/debate/{debateSessionId}",
            new { competitionId, matchId, debateSessionId });

        public static NotificationMessage MatchScheduled(int competitionId, int matchId, string competitionTitle, string? roundName, DateTime? scheduledAtUtc) => new(
            NotificationTypes.MatchScheduled,
            scheduledAtUtc.HasValue ? "Trận đấu đã có lịch" : "Lịch trận đấu đã bị hủy",
            scheduledAtUtc.HasValue
                ? $"{RoundPrefix(roundName)}giải \"{competitionTitle}\" sẽ diễn ra lúc {VnTime(scheduledAtUtc.Value)}. Nhớ check-in trước giờ thi đấu."
                : $"{RoundPrefix(roundName)}giải \"{competitionTitle}\" chưa có giờ thi đấu mới. Ban tổ chức sẽ báo lại.",
            LearnerCompetition(competitionId, "schedule"),
            new { competitionId, matchId, scheduledAt = scheduledAtUtc });

        private static string RoundPrefix(string? roundName)
            => string.IsNullOrWhiteSpace(roundName) ? "Trận của bạn trong " : $"Trận {roundName} của bạn trong ";

        public static NotificationMessage MatchResult(int competitionId, int matchId, string competitionTitle, bool won, bool forfeit, bool isFinal) => new(
            NotificationTypes.MatchResult,
            won ? (isFinal ? "Bạn đã vô địch!" : "Bạn đã thắng trận") : "Kết quả trận đấu",
            (won, forfeit, isFinal) switch
            {
                (true, _, true) => $"Chúc mừng! Bạn đã thắng trận chung kết và vô địch giải \"{competitionTitle}\".",
                (true, true, _) => $"Đối thủ bị xử thua. Bạn đi tiếp ở giải \"{competitionTitle}\".",
                (true, false, _) => $"Bạn đã thắng trận và đi tiếp ở giải \"{competitionTitle}\".",
                (false, true, _) => $"Bạn bị xử thua trận ở giải \"{competitionTitle}\". Xem lý do trong kết quả trận.",
                _ => $"Bạn đã thua trận ở giải \"{competitionTitle}\". Xem điểm và nhận xét trong kết quả trận.",
            },
            $"/debater/competitions/{competitionId}/matches/{matchId}/result",
            new { competitionId, matchId, won, forfeit });

        public static NotificationMessage RegistrationApproved(int competitionId, string title) => new(
            NotificationTypes.RegistrationApproved,
            "Đăng ký giải đã được duyệt",
            $"Bạn đã được duyệt tham gia giải \"{title}\".",
            LearnerCompetition(competitionId, "registration"),
            new { competitionId });

        public static NotificationMessage RegistrationRejected(int competitionId, string title, string? reason) => new(
            NotificationTypes.RegistrationRejected,
            "Đăng ký giải bị từ chối",
            $"Đơn đăng ký giải \"{title}\" bị từ chối.{Reason(reason)}",
            LearnerCompetition(competitionId, "registration"),
            new { competitionId });

        public static NotificationMessage RegistrationRemoved(int competitionId, string title, string? reason) => new(
            NotificationTypes.RegistrationRemoved,
            "Bạn đã bị loại khỏi giải",
            $"Ban tổ chức đã loại bạn khỏi giải \"{title}\".{Reason(reason)}",
            LearnerCompetition(competitionId, "registration"),
            new { competitionId });

        public static NotificationMessage ParticipantAdded(int competitionId, string title) => new(
            NotificationTypes.ParticipantAdded,
            "Bạn đã được thêm vào giải",
            $"Ban tổ chức đã thêm bạn vào giải \"{title}\".",
            LearnerCompetition(competitionId, "registration"),
            new { competitionId });

        public static NotificationMessage RegistrationReceived(int competitionId, string title, string? learnerName) => new(
            NotificationTypes.RegistrationReceived,
            "Có đơn đăng ký mới",
            $"{Name(learnerName, "Một người học")} đã đăng ký giải \"{title}\" và đang chờ duyệt.",
            OrganizerCompetition(competitionId, "registrations"),
            new { competitionId });

        public static NotificationMessage RegistrationWithdrawn(int competitionId, string title, string? learnerName, string? reason) => new(
            NotificationTypes.RegistrationWithdrawn,
            "Thí sinh đã hủy đăng ký",
            $"{Name(learnerName, "Một thí sinh đã được duyệt")} đã hủy đăng ký giải \"{title}\".{Reason(reason)}",
            OrganizerCompetition(competitionId, "registrations"),
            new { competitionId });

        // ---------------------------------------------------------------- 2v2 teams

        public static NotificationMessage TeamInvitationReceived(int competitionId, long requestId, string teamName, string? captainName, string competitionTitle) => new(
            NotificationTypes.TeamInvitationReceived,
            "Lời mời vào đội",
            $"{Name(captainName, "Đội trưởng")} mời bạn vào đội \"{teamName}\" ở giải \"{competitionTitle}\".",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, requestId });

        public static NotificationMessage TeamInvitationAccepted(int competitionId, int teamId, string teamName, string? memberName) => new(
            NotificationTypes.TeamInvitationAccepted,
            "Lời mời đã được chấp nhận",
            $"{Name(memberName, "Người được mời")} đã vào đội \"{teamName}\". Bạn có thể gửi đơn đăng ký cho ban tổ chức.",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamInvitationDeclined(int competitionId, int teamId, string teamName, string? inviteeName, string? reason) => new(
            NotificationTypes.TeamInvitationDeclined,
            "Lời mời bị từ chối",
            $"{Name(inviteeName, "Người được mời")} đã từ chối vào đội \"{teamName}\".{Reason(reason)}",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamInvitationCancelled(int competitionId, string teamName) => new(
            NotificationTypes.TeamInvitationCancelled,
            "Lời mời đã bị thu hồi",
            $"Đội trưởng đội \"{teamName}\" đã thu hồi lời mời bạn vào đội.",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId });

        public static NotificationMessage TeamMemberLeft(int competitionId, int teamId, string teamName, string? memberName) => new(
            NotificationTypes.TeamMemberLeft,
            "Đồng đội đã rời đội",
            $"{Name(memberName, "Đồng đội")} đã rời đội \"{teamName}\". Hãy mời người khác để đủ 2 người.",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamMemberRemoved(int competitionId, int teamId, string teamName) => new(
            NotificationTypes.TeamMemberRemoved,
            "Bạn đã bị mời ra khỏi đội",
            $"Đội trưởng đã mời bạn ra khỏi đội \"{teamName}\".",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamWithdrawn(int competitionId, int teamId, string teamName, string competitionTitle) => new(
            NotificationTypes.TeamWithdrawn,
            "Đội đã rút khỏi giải",
            $"Đội trưởng đã rút đội \"{teamName}\" khỏi giải \"{competitionTitle}\".",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamApproved(int competitionId, int teamId, string teamName, string competitionTitle) => new(
            NotificationTypes.TeamApproved,
            "Đội đã được duyệt",
            $"Đội \"{teamName}\" đã được duyệt tham gia giải \"{competitionTitle}\".",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamRejected(int competitionId, int teamId, string teamName, string competitionTitle) => new(
            NotificationTypes.TeamRejected,
            "Đơn đăng ký của đội bị từ chối",
            $"Đơn đăng ký của đội \"{teamName}\" ở giải \"{competitionTitle}\" bị từ chối. Đội trưởng có thể chỉnh đội và gửi lại.",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamRemoved(int competitionId, int teamId, string teamName, string competitionTitle) => new(
            NotificationTypes.TeamRemoved,
            "Đội đã bị loại khỏi giải",
            $"Ban tổ chức đã loại đội \"{teamName}\" khỏi giải \"{competitionTitle}\".",
            LearnerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        public static NotificationMessage TeamRegistrationSubmitted(int competitionId, int teamId, string teamName, string competitionTitle) => new(
            NotificationTypes.TeamRegistrationSubmitted,
            "Có đội gửi đơn đăng ký",
            $"Đội \"{teamName}\" đã gửi đơn đăng ký giải \"{competitionTitle}\" và đang chờ duyệt.",
            OrganizerCompetition(competitionId, "teams"),
            new { competitionId, teamId });

        // ---------------------------------------------------------------- wallet and packages

        public static NotificationMessage WalletToppedUp(long paymentId, long credits, long balance) => new(
            NotificationTypes.WalletToppedUp,
            "Nạp tiền thành công",
            $"Đã cộng {credits:N0} credit vào ví. Số dư hiện tại: {balance:N0} credit.",
            LearnerPayments + "?tab=payment-history",
            new { paymentId, credits, balance });

        /// <param name="forOrganizer">An organizer package: the organizer pages show it.</param>
        public static NotificationMessage PackagePurchased(long paymentId, string entitlementType, int uses, bool forOrganizer) => new(
            NotificationTypes.PackagePurchased,
            "Thanh toán thành công",
            forOrganizer
                ? $"Đã thêm {uses} lượt tạo giải đấu vào tài khoản của bạn."
                : $"Đã thêm {uses} lượt AI Debate vào tài khoản của bạn.",
            (forOrganizer ? "/organizer/payments" : LearnerPayments) + "?tab=payment-history",
            new { paymentId, entitlementType, uses });

        /// <remarks>The admin's reason is an audit note and is not shown to the learner.</remarks>
        public static NotificationMessage DebatePassesGranted(int amount) => new(
            NotificationTypes.DebatePassesGranted,
            "Bạn được tặng lượt AI Debate",
            $"Quản trị viên đã cấp cho bạn {amount} lượt AI Debate.",
            LearnerPayments + "?tab=usage-history",
            new { amount });

        public static NotificationMessage DebatePassRefunded(int debateSessionId) => new(
            NotificationTypes.DebatePassRefunded,
            "Đã hoàn 1 lượt AI Debate",
            "Phiên AI Debate bị hủy trước khi bạn nộp lập luận nào, nên lượt đã dùng được hoàn lại.",
            LearnerPayments + "?tab=usage-history",
            new { debateSessionId });

        public static NotificationMessage P2pDebatePassRefunded(int participantId) => new(
            NotificationTypes.DebatePassRefunded,
            "Đã hoàn 1 lượt tranh biện P2P",
            "Phiên tranh biện P2P bị hủy trước khi có lập luận nào được nộp, nên lượt đã dùng được hoàn lại.",
            LearnerPayments + "?tab=usage-history",
            new { participantId });

        // ---------------------------------------------------------------- knowledge base (RAG)

        public static NotificationMessage KnowledgeBaseSourceIngested(
            string sourceName,
            int createdSources,
            int createdFacts,
            int skippedDuplicates,
            int skippedRows,
            bool isAdmin)
        {
            var label = string.IsNullOrWhiteSpace(sourceName) ? "tài liệu mới" : sourceName.Trim();
            var details = new System.Collections.Generic.List<string>();
            if (createdSources > 1) details.Add($"{createdSources} nguồn");
            details.Add($"{createdFacts} dữ kiện được tạo");
            if (skippedDuplicates > 0) details.Add($"bỏ qua {skippedDuplicates} trùng lặp");
            if (skippedRows > 0) details.Add($"bỏ qua {skippedRows} dòng lỗi");

            var link = isAdmin ? "/admin/knowledge-base" : "/organizer/knowledge-base";
            return new NotificationMessage(
                NotificationTypes.KnowledgeBaseUpdated,
                "Đã nạp tài liệu vào Kho tri thức RAG",
                $"Hoàn tất nạp \"{label}\": {string.Join(", ", details)}.",
                link,
                new { sourceName = label, createdSources, createdFacts, skippedDuplicates, skippedRows });
        }

        public static NotificationMessage KnowledgeBaseFactUpdated(bool isAdmin) => new(
            NotificationTypes.KnowledgeBaseUpdated,
            "Đã cập nhật dữ kiện RAG",
            "Nội dung dữ kiện trong Kho tri thức RAG đã được cập nhật thành công.",
            isAdmin ? "/admin/knowledge-base" : "/organizer/knowledge-base",
            null);

        // ---------------------------------------------------------------- competition review

        public static NotificationMessage CompetitionReviewSubmitted(int competitionId, string title, string? organizerName, DateTime expectedReviewByUtc) => new(
            NotificationTypes.CompetitionReviewSubmitted,
            "Có giải đấu chờ duyệt",
            $"{Name(organizerName, "Một ban tổ chức")} đã gửi giải \"{title}\" để duyệt. Hạn duyệt dự kiến: {VnTime(expectedReviewByUtc)}.",
            $"/admin/competition-reviews/{competitionId}",
            new { competitionId, expectedReviewBy = expectedReviewByUtc });

        public static NotificationMessage CompetitionApproved(int competitionId, string title, string? note) => new(
            NotificationTypes.CompetitionApproved,
            "Giải đấu đã được duyệt",
            $"Giải \"{title}\" đã được duyệt. Bạn có thể mở đăng ký.{(string.IsNullOrWhiteSpace(note) ? string.Empty : $" Ghi chú: {note.Trim()}")}",
            OrganizerCompetition(competitionId, "review"),
            new { competitionId });

        public static NotificationMessage CompetitionReviewRejected(int competitionId, string title, string? reason) => new(
            NotificationTypes.CompetitionReviewRejected,
            "Giải đấu chưa được duyệt",
            $"Giải \"{title}\" chưa được duyệt.{Reason(reason)} Hãy chỉnh sửa rồi gửi lại.",
            OrganizerCompetition(competitionId, "review"),
            new { competitionId });

        // ---------------------------------------------------------------- admin moderation

        public static NotificationMessage CompetitionBlocked(int competitionId, string title, string reason) => new(
            NotificationTypes.CompetitionBlocked,
            "Giải đấu bị tạm khóa",
            $"Quản trị viên đã tạm khóa giải \"{title}\".{Reason(reason)} Giải bị ẩn khỏi trang chính và tạm dừng mọi thao tác.",
            OrganizerCompetition(competitionId),
            new { competitionId });

        public static NotificationMessage CompetitionUnblocked(int competitionId, string title) => new(
            NotificationTypes.CompetitionUnblocked,
            "Giải đấu đã được mở khóa",
            $"Quản trị viên đã mở khóa giải \"{title}\". Bạn có thể tiếp tục quản lý giải.",
            OrganizerCompetition(competitionId),
            new { competitionId });

        public static NotificationMessage CompetitionHidden(int competitionId, string title, string? reason) => new(
            NotificationTypes.CompetitionHidden,
            "Giải đấu bị ẩn khỏi trang chính",
            $"Quản trị viên đã ẩn giải \"{title}\" khỏi trang chính.{Reason(reason)} Người đã tham gia vẫn vào được giải.",
            OrganizerCompetition(competitionId),
            new { competitionId });

        public static NotificationMessage CompetitionUnhidden(int competitionId, string title) => new(
            NotificationTypes.CompetitionUnhidden,
            "Giải đấu hiện lại trên trang chính",
            $"Giải \"{title}\" đã hiện lại trên trang chính.",
            OrganizerCompetition(competitionId),
            new { competitionId });

        public static NotificationMessage CompetitionTopicBlocked(int competitionId, string title, string topicTitle, string reason) => new(
            NotificationTypes.CompetitionTopicBlocked,
            "Một đề thi bị khóa",
            $"Quản trị viên đã khóa đề \"{topicTitle}\" của giải \"{title}\".{Reason(reason)} Đề này không dùng được cho trận đấu.",
            OrganizerCompetition(competitionId, "topics"),
            new { competitionId });

        // ---------------------------------------------------------------- 1v1 challenges & P2P rooms

        private const string ChallengesPage = "/debater/matches?tab=1v1";
        private const string Matches2v2Page = "/debater/matches?tab=2v2";

        public static NotificationMessage ChallengeReceived(
            int challengeId,
            string? challengerName,
            string? topicTitle,
            int? senderUserId = null,
            string? senderAvatarUrl = null,
            string debateMode = "1v1") => new(
            NotificationTypes.ChallengeReceived,
            debateMode == "2v2" ? "Lời mời tranh biện 2v2" : "Lời mời tranh biện 1v1",
            string.IsNullOrWhiteSpace(topicTitle)
                ? $"{Name(challengerName, "Một người chơi")} mời bạn tham gia phòng tranh biện {debateMode}."
                : $"{Name(challengerName, "Một người chơi")} mời bạn tham gia phòng tranh biện {debateMode} (Chủ đề: \"{topicTitle.Trim()}\").",
            debateMode == "2v2" ? Matches2v2Page : ChallengesPage,
            new
            {
                challengeId,
                invitationId = challengeId,
                debateMode,
                senderUserId,
                senderDisplayName = Name(challengerName, "Một người chơi"),
                senderAvatarUrl,
            });

        public static NotificationMessage ChallengeAccepted(
            int challengeId,
            int debateSessionId,
            string? challengedName,
            int? senderUserId = null,
            string? senderAvatarUrl = null,
            string? roomCode = null,
            string debateMode = "1v1") => new(
            NotificationTypes.ChallengeAccepted,
            "Lời mời được chấp nhận",
            $"{Name(challengedName, "Đối thủ")} đã chấp nhận lời mời tham gia phòng.",
            $"/debater/debate/{debateSessionId}?mode={debateMode}",
            new
            {
                challengeId,
                invitationId = challengeId,
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode,
                senderUserId,
                senderDisplayName = Name(challengedName, "Đối thủ"),
                senderAvatarUrl,
            });

        public static NotificationMessage ChallengeDeclined(
            int challengeId,
            string? challengedName,
            int? senderUserId = null,
            string? senderAvatarUrl = null,
            string debateMode = "1v1") => new(
            NotificationTypes.ChallengeDeclined,
            "Lời mời bị từ chối",
            $"{Name(challengedName, "Đối thủ")} đã từ chối lời mời tham gia phòng.",
            debateMode == "2v2" ? Matches2v2Page : ChallengesPage,
            new
            {
                challengeId,
                invitationId = challengeId,
                debateMode,
                senderUserId,
                senderDisplayName = Name(challengedName, "Đối thủ"),
                senderAvatarUrl,
            });

        public static NotificationMessage ChallengeCancelled(int challengeId, string? challengerName) => new(
            NotificationTypes.ChallengeCancelled,
            "Lời thách đấu đã bị hủy",
            $"{Name(challengerName, "Người thách đấu")} đã hủy lời thách đấu 1v1 gửi bạn.",
            ChallengesPage,
            new { challengeId, invitationId = challengeId, debateMode = "1v1" });

        public static NotificationMessage P2pRoomJoined(
            int debateSessionId,
            string? roomCode,
            string debateMode,
            int senderUserId,
            string? senderName,
            string? senderAvatarUrl) => new(
            NotificationTypes.P2pRoomJoined,
            debateMode == "2v2" ? "Thành viên mới vào phòng 2v2" : "Đối thủ đã vào phòng 1v1",
            debateMode == "2v2"
                ? $"{Name(senderName, "Một người chơi")} đã tham gia phòng tranh biện 2v2."
                : $"{Name(senderName, "Một người chơi")} đã tham gia phòng tranh biện 1v1 của bạn.",
            $"/debater/debate/{debateSessionId}?mode={debateMode}",
            new
            {
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode,
                senderUserId,
                senderDisplayName = Name(senderName, "Một người chơi"),
                senderAvatarUrl,
            });

        public static NotificationMessage P2pRoomReady(
            int debateSessionId,
            string? roomCode,
            string debateMode) => new(
            NotificationTypes.P2pRoomReady,
            debateMode == "2v2" ? "Phòng 2v2 đã đủ 4 người" : "Phòng 1v1 đã đủ 2 người",
            debateMode == "2v2"
                ? "Phòng tranh biện 2v2 đã đủ người chơi."
                : "Phòng tranh biện 1v1 đã đủ người chơi.",
            $"/debater/debate/{debateSessionId}?mode={debateMode}",
            new
            {
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode,
            });

        public static NotificationMessage P2pRoomCancelled(
            int debateSessionId,
            string? roomCode,
            string debateMode,
            int? senderUserId = null,
            string? senderName = null,
            string? senderAvatarUrl = null,
            bool hostLeft = true) => new(
            NotificationTypes.P2pRoomCancelled,
            debateMode == "2v2" ? "Phòng tranh biện 2v2 đã bị hủy" : "Phòng tranh biện 1v1 đã bị hủy",
            hostLeft
                ? string.IsNullOrWhiteSpace(roomCode)
                    ? $"Chủ phòng {Name(senderName, "Chủ phòng")} đã rời phòng. Phòng tranh biện đã bị hủy."
                    : $"Chủ phòng {Name(senderName, "Chủ phòng")} đã rời phòng. Phòng tranh biện {roomCode} đã bị hủy."
                : string.IsNullOrWhiteSpace(roomCode)
                    ? "Phòng tranh biện bạn tham gia đã bị hủy."
                    : $"Phòng tranh biện {roomCode} đã bị hủy.",
            debateMode == "2v2" ? Matches2v2Page : ChallengesPage,
            new
            {
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode,
                senderUserId,
                senderDisplayName = senderName,
                senderAvatarUrl,
            });

        public static NotificationMessage P2pPlayerLeft1v1(
            int debateSessionId,
            string? roomCode,
            int senderUserId,
            string? senderName,
            string? senderAvatarUrl) => new(
            NotificationTypes.P2pPlayerLeft,
            "Đối thủ đã rời phòng 1v1",
            $"{Name(senderName, "Đối thủ")} đã rời phòng tranh biện 1v1.",
            $"/debater/debate/{debateSessionId}?mode=1v1",
            new
            {
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode = "1v1",
                senderUserId,
                senderDisplayName = Name(senderName, "Đối thủ"),
                senderAvatarUrl,
            });

        public static NotificationMessage P2pTeammateLeft2v2(
            int debateSessionId,
            string? roomCode,
            int senderUserId,
            string? senderName,
            string? senderAvatarUrl) => new(
            NotificationTypes.P2pTeammateLeft,
            "Đồng đội đã rời phòng 2v2",
            $"Đồng đội {Name(senderName, "Một thành viên")} đã rời phòng tranh biện.",
            $"/debater/debate/{debateSessionId}?mode=2v2",
            new
            {
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode = "2v2",
                senderUserId,
                senderDisplayName = Name(senderName, "Một thành viên"),
                senderAvatarUrl,
            });

        public static NotificationMessage P2pOpponentLeft2v2(
            int debateSessionId,
            string? roomCode,
            int senderUserId,
            string? senderName,
            string? senderAvatarUrl) => new(
            NotificationTypes.P2pOpponentLeft,
            "Đối thủ đã rời phòng 2v2",
            $"Đối thủ {Name(senderName, "Một người chơi")} đã rời phòng tranh biện.",
            $"/debater/debate/{debateSessionId}?mode=2v2",
            new
            {
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode = "2v2",
                senderUserId,
                senderDisplayName = Name(senderName, "Một người chơi"),
                senderAvatarUrl,
            });

        public static NotificationMessage P2pPlayerForfeited(
            int debateSessionId,
            string? roomCode,
            string debateMode,
            int senderUserId,
            string? senderName,
            string? senderAvatarUrl,
            bool sessionCancelled = false) => new(
            NotificationTypes.P2pPlayerForfeited,
            "Người chơi bỏ cuộc",
            $"{Name(senderName, "Một người chơi")} đã bỏ cuộc trong trận tranh biện.",
            sessionCancelled
                ? (debateMode == "2v2" ? Matches2v2Page : ChallengesPage)
                : $"/debater/debate/{debateSessionId}?mode={debateMode}",
            new
            {
                debateSessionId,
                roomId = debateSessionId,
                roomCode,
                debateMode,
                senderUserId,
                senderDisplayName = Name(senderName, "Một người chơi"),
                senderAvatarUrl,
            });

        // ---------------------------------------------------------------- AI reports

        public static NotificationMessage AiReportReady(int debateSessionId, string? topicTitle) => new(
            NotificationTypes.AiReportReady,
            "Báo cáo AI đã sẵn sàng",
            string.IsNullOrWhiteSpace(topicTitle)
                ? "AI đã chấm xong phiên tranh biện của bạn. Xem điểm và nhận xét."
                : $"AI đã chấm xong phiên \"{topicTitle}\". Xem điểm và nhận xét.",
            $"/debater/debate/{debateSessionId}/result",
            new { debateSessionId });

        public static NotificationMessage MatchAiReviewReady(int competitionId, int matchId, string competitionTitle) => new(
            NotificationTypes.MatchAiReviewReady,
            "Trận đấu chờ duyệt kết quả",
            $"AI đã chấm xong một trận của giải \"{competitionTitle}\". Hãy xem lại và xác nhận kết quả.",
            $"/organizer/competitions/{competitionId}/matches/{matchId}/review",
            new { competitionId, matchId });

        public static NotificationMessage CompetitionJudgeAdded(int competitionId, string competitionTitle) => new(
            NotificationTypes.CompetitionJudgeAdded,
            "Bạn được mời làm Giám khảo",
            $"Ban tổ chức giải \"{competitionTitle}\" đã thêm bạn vào danh sách giám khảo của giải đấu. Bạn sẽ chấm các trận được phân công.",
            $"/organizer/competitions/{competitionId}?tab=sessions",
            new { competitionId });

        public static NotificationMessage CompetitionMatchJudgeAssigned(int competitionId, int matchId, string competitionTitle) => new(
            NotificationTypes.CompetitionMatchJudgeAssigned,
            "Bạn được phân công chấm trận đấu",
            $"Ban tổ chức giải \"{competitionTitle}\" đã phân công bạn chấm một trận đấu.",
            $"/organizer/competitions/{competitionId}/matches/{matchId}/review",
            new { competitionId, matchId });

        // ---------------------------------------------------------------- certificates

        private const string LearnerCertificates = "/debater/certificates";

        public static NotificationMessage CompetitionCertificatesReady(int competitionId, string tournamentName) => new(
            NotificationTypes.CompetitionCertificatesReady,
            "Phát hành giấy chứng nhận cho thí sinh",
            $"Giải đấu \"{tournamentName}\" đã hoàn thành. Hãy phát hành giấy chứng nhận cho các thí sinh tham gia.",
            OrganizerCompetition(competitionId, "certificate"),
            new { competitionId });

        public static NotificationMessage CertificateIssued(long certificateId, int competitionId, string tournamentName, string achievementLabel, string certificateCode) => new(
            NotificationTypes.CertificateIssued,
            "Bạn nhận được giấy chứng nhận",
            $"Ban tổ chức giải \"{tournamentName}\" đã cấp cho bạn giấy chứng nhận {achievementLabel}. Mã chứng nhận: {certificateCode}.",
            LearnerCertificates,
            new { certificateId, competitionId, certificateCode });

        public static NotificationMessage CertificateRevoked(long certificateId, int competitionId, string tournamentName, string achievementLabel, string certificateCode, string? reason, bool forOrganizer) => new(
            NotificationTypes.CertificateRevoked,
            "Giấy chứng nhận đã bị thu hồi",
            (forOrganizer
                ? $"Quản trị viên đã thu hồi giấy chứng nhận {achievementLabel} (mã {certificateCode}) của giải \"{tournamentName}\"."
                : $"Giấy chứng nhận {achievementLabel} (mã {certificateCode}) của giải \"{tournamentName}\" đã bị thu hồi.")
                + Reason(reason),
            forOrganizer ? OrganizerCompetition(competitionId, "certificate") : LearnerCertificates,
            new { certificateId, competitionId, certificateCode });

        // ----------------------------------------------------------------

        private static string Name(string? name, string fallback) => string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();

        private static string Reason(string? reason)
            => string.IsNullOrWhiteSpace(reason) ? string.Empty : $" Lý do: {reason.Trim()}";
    }
}
