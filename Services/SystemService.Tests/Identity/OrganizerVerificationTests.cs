using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Identity.Implementations;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;
using Xunit;

namespace SystemService.Tests.Identity
{
    public class OrganizerVerificationTests
    {
        private static readonly byte[] FakePng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };
        private static readonly byte[] FakePdf = { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34 };

        private sealed class InMemoryMediaStorage : IMediaStorage
        {
            private readonly Dictionary<string, byte[]> _files = new();
            public Task SaveAsync(string key, Stream content, CancellationToken ct = default)
            {
                using var ms = new MemoryStream();
                content.CopyTo(ms);
                _files[key] = ms.ToArray();
                return Task.CompletedTask;
            }
            public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
            {
                if (_files.TryGetValue(key, out var bytes))
                    return Task.FromResult<Stream?>(new MemoryStream(bytes));
                return Task.FromResult<Stream?>(null);
            }
            public Task DeleteAsync(string key, CancellationToken ct = default)
            {
                _files.Remove(key);
                return Task.CompletedTask;
            }
        }

        private static SystemDbContext CreateDb(string name)
        {
            var opts = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase(name)
                .Options;
            return new SystemDbContext(opts);
        }

        private static VerificationDocumentUploadItem MakeDoc(string docType, string fileName = "doc.png", bool pdf = false)
        {
            var bytes = pdf ? FakePdf : FakePng;
            return new VerificationDocumentUploadItem
            {
                DocType = docType,
                FileName = fileName,
                ContentType = pdf ? "application/pdf" : "image/png",
                Length = bytes.Length,
                Content = new MemoryStream(bytes),
            };
        }

        [Fact]
        public async Task Submit_Tier1_WithoutCCCD_AllowsOptionalOrMultipleCapabilityProofs()
        {
            await using var db = CreateDb(nameof(Submit_Tier1_WithoutCCCD_AllowsOptionalOrMultipleCapabilityProofs));
            db.Users.Add(new User
            {
                UserId = 10,
                FullName = "Club Lead",
                Email = "club@test.local",
                IsEmailVerified = true,
                OrganizerVerificationStatus = OrganizerVerificationStatuses.Unverified,
            });
            await db.SaveChangesAsync();

            var svc = new OrganizerVerificationService(db, new InMemoryMediaStorage());
            var res = await svc.SubmitAsync(10, new SubmitOrganizerVerificationRequest
            {
                OrganizationType = "Club",
                OrganizationName = "FPT Debate Club",
                RepresentativeName = "Nguyen Van A",
                ContactPhone = "0901234567",
                LegalDeclarationAccepted = true,
                Documents = new List<VerificationDocumentUploadItem>
                {
                    MakeDoc(OrganizerVerificationDocTypes.OrgCapabilityProof, "thu-gioi-thieu.pdf", pdf: true),
                    MakeDoc(OrganizerVerificationDocTypes.OrgCapabilityProof, "su-kien-cu.png"),
                }
            });

            Assert.True(res.Success);
            Assert.Equal(2, res.Data!.Documents.Count);
        }

        [Fact]
        public async Task FullLifecycle_Submit_NeedRevision_Resubmit_ApproveTier1And2_Revoke()
        {
            await using var db = CreateDb(nameof(FullLifecycle_Submit_NeedRevision_Resubmit_ApproveTier1And2_Revoke));
            db.Users.AddRange(
                new User { UserId = 1, FullName = "Admin", Email = "admin@test.local", IsEmailVerified = true },
                new User
                {
                    UserId = 20,
                    FullName = "Org Judge",
                    Email = "org.judge@test.local",
                    IsEmailVerified = true,
                    OrganizerVerificationStatus = OrganizerVerificationStatuses.Unverified,
                    CanJudgeMatches = false,
                });
            await db.SaveChangesAsync();

            var svc = new OrganizerVerificationService(db, new InMemoryMediaStorage());

            // 1. Submit Tier 1 + Tier 2 as Individual (no CCCD required)
            var submit1 = await svc.SubmitAsync(20, new SubmitOrganizerVerificationRequest
            {
                OrganizationType = "Individual",
                RepresentativeName = "Tran Thi B",
                ContactPhone = "0912345678",
                LegalDeclarationAccepted = true,
                RequestJudgingAuthority = true,
                JudgingExperienceSummary = "3 năm làm giám khảo giải WSDC và VDO cấp quốc gia",
                CodeOfConductAccepted = true,
                Documents = new List<VerificationDocumentUploadItem>
                {
                    MakeDoc(OrganizerVerificationDocTypes.OrgCapabilityProof, "minh-chung-giai.png"),
                    MakeDoc(OrganizerVerificationDocTypes.AdjudicatorCert, "cert.pdf", pdf: true),
                }
            });
            Assert.True(submit1.Success);
            Assert.Equal("Pending", submit1.Data!.Status);

            var userAfterSubmit = await db.Users.FindAsync(20);
            Assert.Equal(OrganizerVerificationStatuses.Pending, userAfterSubmit!.OrganizerVerificationStatus);
            Assert.True(OrganizerVerificationStatuses.IsBlockedFromOrganizerActions(userAfterSubmit.OrganizerVerificationStatus));

            // 2. Admin requests revision
            var rev = await svc.AdminRequestRevisionAsync(1, submit1.Data.RequestId, new RejectOrReviseVerificationRequest
            {
                Note = "Vui lòng bổ sung chứng chỉ giám khảo rõ nét hơn."
            });
            Assert.True(rev.Success);
            Assert.Equal("NeedRevision", rev.Data!.Status);
            Assert.Equal(OrganizerVerificationStatuses.NeedRevision, (await db.Users.FindAsync(20))!.OrganizerVerificationStatus);

            // 3. Organizer resubmits
            var submit2 = await svc.SubmitAsync(20, new SubmitOrganizerVerificationRequest
            {
                OrganizationType = "Individual",
                RepresentativeName = "Tran Thi B",
                ContactPhone = "0912345678",
                LegalDeclarationAccepted = true,
                RequestJudgingAuthority = true,
                JudgingExperienceSummary = "3 năm làm giám khảo giải WSDC và VDO cấp quốc gia",
                CodeOfConductAccepted = true,
                Documents = new List<VerificationDocumentUploadItem>
                {
                    MakeDoc(OrganizerVerificationDocTypes.OrgCapabilityProof, "minh-chung-giai.png"),
                    MakeDoc(OrganizerVerificationDocTypes.AdjudicatorCert, "cert_clear.pdf", pdf: true),
                }
            });
            Assert.True(submit2.Success);

            // 4. Admin approves BOTH Tier 1 & Tier 2
            var approved = await svc.AdminApproveAsync(1, submit2.Data!.RequestId, new ApproveOrganizerVerificationRequest
            {
                ApproveJudgingAuthority = true,
                Note = "Hồ sơ hợp lệ, đủ năng lực giám khảo."
            });
            Assert.True(approved.Success);
            Assert.True(approved.Data!.ApprovedJudgingAuthority);

            var verifiedUser = await db.Users.FindAsync(20);
            Assert.Equal(OrganizerVerificationStatuses.Verified, verifiedUser!.OrganizerVerificationStatus);
            Assert.True(verifiedUser.CanJudgeMatches);
            Assert.False(OrganizerVerificationStatuses.IsBlockedFromOrganizerActions(verifiedUser.OrganizerVerificationStatus));
            Assert.False(OrganizerVerificationStatuses.IsBlockedFromJudgingOverride(verifiedUser.OrganizerVerificationStatus, verifiedUser.CanJudgeMatches));

            // 5. Admin revokes verification
            var revoked = await svc.AdminRevokeUserAsync(1, 20, new RevokeOrganizerVerificationRequest
            {
                Reason = "Vi phạm quy chế chấm điểm giải đấu."
            });
            Assert.True(revoked.Success);

            var revokedUser = await db.Users.FindAsync(20);
            Assert.Equal(OrganizerVerificationStatuses.Revoked, revokedUser!.OrganizerVerificationStatus);
            Assert.False(revokedUser.CanJudgeMatches);
            Assert.True(OrganizerVerificationStatuses.IsBlockedFromOrganizerActions(revokedUser.OrganizerVerificationStatus));
        }

        [Fact]
        public async Task Approve_Tier1Only_NoFiles_SucceedsAndBlocksJudgingOverride()
        {
            await using var db = CreateDb(nameof(Approve_Tier1Only_NoFiles_SucceedsAndBlocksJudgingOverride));
            db.Users.AddRange(
                new User { UserId = 1, FullName = "Admin", Email = "admin@test.local", IsEmailVerified = true },
                new User
                {
                    UserId = 30,
                    FullName = "Enterprise Org",
                    Email = "ent@test.local",
                    IsEmailVerified = true,
                    OrganizerVerificationStatus = OrganizerVerificationStatuses.Unverified,
                });
            await db.SaveChangesAsync();

            var svc = new OrganizerVerificationService(db, new InMemoryMediaStorage());
            var submit = await svc.SubmitAsync(30, new SubmitOrganizerVerificationRequest
            {
                OrganizationType = "Enterprise",
                OrganizationName = "ABC Corp",
                RepresentativeName = "Le Van C",
                ContactPhone = "0988777666",
                LegalDeclarationAccepted = true,
                RequestJudgingAuthority = false,
                Documents = new List<VerificationDocumentUploadItem>()
            });
            Assert.True(submit.Success);

            var approved = await svc.AdminApproveAsync(1, submit.Data!.RequestId, new ApproveOrganizerVerificationRequest
            {
                ApproveJudgingAuthority = false
            });
            Assert.True(approved.Success);

            var user = await db.Users.FindAsync(30);
            Assert.Equal(OrganizerVerificationStatuses.Verified, user!.OrganizerVerificationStatus);
            Assert.False(user.CanJudgeMatches);
            Assert.False(OrganizerVerificationStatuses.IsBlockedFromOrganizerActions(user.OrganizerVerificationStatus));
            Assert.True(OrganizerVerificationStatuses.IsBlockedFromJudgingOverride(user.OrganizerVerificationStatus, user.CanJudgeMatches));
        }
    }
}
