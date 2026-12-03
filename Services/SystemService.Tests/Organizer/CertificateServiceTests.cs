using Microsoft.EntityFrameworkCore;
using SystemService.BLL.DTOs.Competition.Certificate;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    public class CertificateServiceTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private const int OwnerId = Outsider;

        public void Dispose() => _harness.Dispose();

        private int SeedTournament(string status = "Completed", bool finalConfirmed = true)
        {
            using var db = _harness.CreateContext();
            var now = DateTime.UtcNow;

            var owner = db.Users.First(u => u.UserId == OwnerId);
            owner.FullName = "Nguyễn Văn Tổ Chức";
            owner.OrganizationName = "Câu Lạc Bộ Tranh Biện FPT";

            var userA = db.Users.First(u => u.UserId == UserA);
            userA.FullName = "Trần Minh Quân";

            var userB = db.Users.First(u => u.UserId == UserB);
            userB.FullName = "Lê Hoàng Anh";

            var comp = new CompetitionEntity
            {
                Title = "Giải Tranh Biện Mùa Thu 2026",
                CreatedBy = OwnerId,
                CompetitionType = "INDIVIDUAL",
                Status = status,
                MaxParticipants = 4,
                RegistrationStart = now.AddDays(-10),
                RegistrationEnd = now.AddDays(-5),
                StartDate = now.AddDays(-3),
                StartedAt = now.AddDays(-3),
                EndDate = now.AddDays(-1),
                CompletedAt = status == "Completed" ? now.AddDays(-1) : null,
            };
            db.Competitions.Add(comp);
            db.SaveChanges();

            var round = new CompetitionRound
            {
                CompetitionId = comp.CompetitionId,
                RoundNumber = 1,
                RoundName = "Final",
                Status = finalConfirmed ? "Completed" : "Ongoing",
            };
            db.CompetitionRounds.Add(round);
            db.SaveChanges();

            var finalMatch = new CompetitionMatch
            {
                CompetitionId = comp.CompetitionId,
                CompetitionRoundId = round.CompetitionRoundId,
                MatchNumber = 1,
                BracketPosition = 1,
                NextMatchId = null,
                Status = finalConfirmed ? "Completed" : "Scheduled",
                WinnerUserId = finalConfirmed ? UserA : null,
            };
            db.CompetitionMatches.Add(finalMatch);
            db.SaveChanges();

            db.MatchParticipants.AddRange(
                new MatchParticipant
                {
                    CompetitionMatchId = finalMatch.CompetitionMatchId,
                    UserId = UserA,
                    Side = "PRO",
                    FinalScore = 92.5m,
                    IsWinner = finalConfirmed,
                },
                new MatchParticipant
                {
                    CompetitionMatchId = finalMatch.CompetitionMatchId,
                    UserId = UserB,
                    Side = "CON",
                    FinalScore = 85.0m,
                    IsWinner = false,
                }
            );
            db.SaveChanges();
            return comp.CompetitionId;
        }

        [Fact]
        public async Task IssueCertificate_Succeeds_AndGeneratesUniqueCode()
        {
            int compId = SeedTournament();
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            var res = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });

            Assert.True(res.Success, res.Message);
            Assert.NotNull(res.Data);
            Assert.StartsWith($"ADPP-{DateTime.UtcNow.Year}-", res.Data!.CertificateCode);
            Assert.Equal("Trần Minh Quân", res.Data.RecipientName);
            Assert.Equal("Giải Tranh Biện Mùa Thu 2026", res.Data.TournamentName);
            Assert.Equal("Câu Lạc Bộ Tranh Biện FPT", res.Data.OrganizerName);
            Assert.Equal("Champion", res.Data.Achievement);
            Assert.Equal("Quán quân", res.Data.AchievementLabel);
            Assert.Equal(CertificateStatuses.Valid, res.Data.Status);
        }

        [Fact]
        public async Task IssueCertificate_Fails_WhenTournamentNotCompleted()
        {
            int compId = SeedTournament(status: "Ongoing", finalConfirmed: true);
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            var res = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });

            Assert.False(res.Success);
            Assert.Equal(CompetitionErrorCodes.Conflict, res.Errors);
        }

        [Fact]
        public async Task IssueCertificate_Fails_WhenResultsNotConfirmed()
        {
            int compId = SeedTournament(status: "Completed", finalConfirmed: false);
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            var res = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });

            Assert.False(res.Success);
            Assert.Equal(CompetitionErrorCodes.Conflict, res.Errors);
        }

        [Fact]
        public async Task IssueCertificate_Fails_WhenDuplicateValidCertificate()
        {
            int compId = SeedTournament();
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            var first = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });
            Assert.True(first.Success);

            var duplicate = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });
            Assert.False(duplicate.Success);
            Assert.Equal(CompetitionErrorCodes.Conflict, duplicate.Errors);
        }

        [Fact]
        public async Task IssueCertificate_Fails_WhenNotOwningOrganizer()
        {
            int compId = SeedTournament();
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            var res = await service.IssueAsync(UserB, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });

            Assert.False(res.Success);
            Assert.Equal(CompetitionErrorCodes.Forbidden, res.Errors);
        }

        [Fact]
        public async Task IssueCertificate_Fails_WhenWrongAchievementOrIneligibleUser()
        {
            int compId = SeedTournament();
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            // UserB is Runner-up, not Champion
            var wrongAchievement = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserB,
                Achievement = CertificateAchievements.Champion,
            });
            Assert.False(wrongAchievement.Success);
            Assert.Equal(CompetitionErrorCodes.BadRequest, wrongAchievement.Errors);

            // Arbitrary fake achievement rejected
            var fakeAchievement = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = "Super Ultra VIP",
            });
            Assert.False(fakeAchievement.Success);
            Assert.Equal(CompetitionErrorCodes.BadRequest, fakeAchievement.Errors);
        }

        [Fact]
        public async Task VerifyAndRevokeAndReissue_FullLifecycle()
        {
            int compId = SeedTournament();
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            var issued = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });
            Assert.True(issued.Success);
            var code1 = issued.Data!.CertificateCode;
            var certId1 = issued.Data.Id;

            // Public verify valid
            var verifyValid = await service.VerifyByCodeAsync(code1);
            Assert.True(verifyValid.Success);
            Assert.Equal("Valid", verifyValid.Data!.VerificationStatus);
            Assert.Equal("Trần Minh Quân", verifyValid.Data.RecipientName);

            // Public verify not found
            var verifyMissing = await service.VerifyByCodeAsync("ADPP-2026-DEADBEEF");
            Assert.True(verifyMissing.Success);
            Assert.Equal("NotFound", verifyMissing.Data!.VerificationStatus);

            // Non-admin revoke forbidden
            var nonAdminRevoke = await service.RevokeAsync(OwnerId, isAdmin: false, certId1, new RevokeCertificateRequest { Reason = "Sai tên" });
            Assert.False(nonAdminRevoke.Success);
            Assert.Equal(CompetitionErrorCodes.Forbidden, nonAdminRevoke.Errors);

            // Admin revoke without reason rejected
            var noReasonRevoke = await service.RevokeAsync(OwnerId, isAdmin: true, certId1, new RevokeCertificateRequest { Reason = "   " });
            Assert.False(noReasonRevoke.Success);
            Assert.Equal(CompetitionErrorCodes.BadRequest, noReasonRevoke.Errors);

            // Admin revoke with reason succeeds
            var revoked = await service.RevokeAsync(OwnerId, isAdmin: true, certId1, new RevokeCertificateRequest { Reason = "Phát hành nhầm thông tin" });
            Assert.True(revoked.Success);
            Assert.Equal(CertificateStatuses.Revoked, revoked.Data!.Status);

            // Verify revoked certificate still searchable and reports Revoked
            var verifyRevoked = await service.VerifyByCodeAsync(code1);
            Assert.Equal("Revoked", verifyRevoked.Data!.VerificationStatus);
            Assert.Equal("Phát hành nhầm thông tin", verifyRevoked.Data.RevocationReason);

            // Re-issue after revoke succeeds with a brand-new code and preserves history
            var reissued = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });
            Assert.True(reissued.Success);
            Assert.NotEqual(code1, reissued.Data!.CertificateCode);
            Assert.Equal(2, await db.TournamentCertificates.CountAsync(c => c.TournamentId == compId && c.UserId == UserA));
        }

        [Fact]
        public async Task SnapshotImmutability_UpdatingUserAndCompetitionDoesNotAlterIssuedCertificate()
        {
            int compId = SeedTournament();
            using var db = _harness.CreateContext();
            var service = new CertificateService(db);

            var issued = await service.IssueAsync(OwnerId, isAdmin: false, new IssueCertificateRequest
            {
                TournamentId = compId,
                UserId = UserA,
                Achievement = CertificateAchievements.Champion,
            });
            Assert.True(issued.Success);
            var code = issued.Data!.CertificateCode;

            // Mutate User and Competition afterwards
            var userA = await db.Users.FirstAsync(u => u.UserId == UserA);
            userA.FullName = "Tên Mới Sau Khi Đổi";
            var comp = await db.Competitions.FirstAsync(c => c.CompetitionId == compId);
            comp.Title = "Tên Giải Mới";
            await db.SaveChangesAsync();

            var verified = await service.VerifyByCodeAsync(code);
            Assert.Equal("Trần Minh Quân", verified.Data!.RecipientName);
            Assert.Equal("Giải Tranh Biện Mùa Thu 2026", verified.Data.TournamentName);
        }
    }
}
