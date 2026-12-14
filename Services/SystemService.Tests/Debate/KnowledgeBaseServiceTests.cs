using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.DTOs.KnowledgeBase;
using SystemService.BLL.Services.KnowledgeBase.Implementations;
using SystemService.Controllers;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;
using Xunit;

namespace SystemService.Tests.Debate
{
    public class KnowledgeBaseServiceTests
    {
        private sealed class FakeHttpMessageHandler : HttpMessageHandler
        {
            public HttpRequestMessage? LastRequest { get; private set; }
            public string? LastBody { get; private set; }
            public HttpStatusCode StatusToReturn { get; set; } = HttpStatusCode.OK;
            public string ResponseBody { get; set; } = "{}";

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastRequest = request;
                LastBody = request.Content != null
                    ? await request.Content.ReadAsStringAsync(cancellationToken)
                    : null;
                return new HttpResponseMessage(StatusToReturn)
                {
                    Content = new StringContent(ResponseBody, Encoding.UTF8, "application/json")
                };
            }
        }

        private sealed class FakeFactory : IHttpClientFactory
        {
            private readonly HttpClient _client;
            public FakeFactory(HttpMessageHandler handler)
            {
                _client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:8000/") };
            }
            public HttpClient CreateClient(string name) => _client;
        }

        [Fact]
        public async Task CreateSource_RejectsInvalidTopic_WithoutCallingEvaluator()
        {
            var handler = new FakeHttpMessageHandler();
            var svc = new KnowledgeBaseService(new FakeFactory(handler), NullLogger<KnowledgeBaseService>.Instance);

            var (code, body) = await svc.CreateSourceAsync(new CreateKnowledgeSourceRequest
            {
                Topic = "General",
                RawText = "Some fact"
            });

            Assert.Equal(400, code);
            Assert.False(body.Success);
            Assert.Equal(TopicCategories.InvalidMessage, body.Message);
            Assert.Null(handler.LastRequest);
            var serialized = System.Text.Json.JsonSerializer.Serialize(body);
            Assert.Contains("\"Data\":null", serialized);
        }

        [Fact]
        public async Task CreateSource_NormalizesVietnameseTopic_AndForwardsToEvaluator()
        {
            var handler = new FakeHttpMessageHandler
            {
                StatusToReturn = HttpStatusCode.Created,
                ResponseBody = "{\"source_id\":\"11111111-1111-1111-1111-111111111111\",\"created_facts\":1}"
            };
            var svc = new KnowledgeBaseService(new FakeFactory(handler), NullLogger<KnowledgeBaseService>.Instance);

            var (code, body) = await svc.CreateSourceAsync(new CreateKnowledgeSourceRequest
            {
                Topic = "Giáo dục",
                Title = "Bao cao",
                RawText = "Ty le biet chu dat 95%."
            });

            Assert.Equal(201, code);
            Assert.True(body.Success);
            Assert.Equal("http://localhost:8000/rag/knowledge-base/sources", handler.LastRequest!.RequestUri!.ToString());
            Assert.Contains("\"topic\":\"education\"", handler.LastBody);
        }

        [Fact]
        public async Task UpdateFactStatus_RejectsUnknownStatus()
        {
            var handler = new FakeHttpMessageHandler();
            var svc = new KnowledgeBaseService(new FakeFactory(handler), NullLogger<KnowledgeBaseService>.Instance);

            var (code, body) = await svc.UpdateFactStatusAsync(
                Guid.NewGuid(),
                new UpdateFactStatusRequest { Status = "invalid_status" });

            Assert.Equal(400, code);
            Assert.False(body.Success);
            Assert.Null(handler.LastRequest);
        }

        [Fact]
        public async Task BatchUpdateStatus_ForwardsApprovedStatus()
        {
            var handler = new FakeHttpMessageHandler
            {
                StatusToReturn = HttpStatusCode.OK,
                ResponseBody = "{\"updated_count\":2,\"status\":\"approved\"}"
            };
            var svc = new KnowledgeBaseService(new FakeFactory(handler), NullLogger<KnowledgeBaseService>.Instance);

            var (code, body) = await svc.BatchUpdateFactStatusAsync(new BatchUpdateFactStatusRequest
            {
                FactIds = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() },
                Status = "APPROVED"
            });

            Assert.Equal(200, code);
            Assert.True(body.Success);
            Assert.Equal("http://localhost:8000/rag/knowledge-base/facts/batch-status", handler.LastRequest!.RequestUri!.ToString());
            Assert.Contains("\"status\":\"approved\"", handler.LastBody);
        }

        [Fact]
        public void KnowledgeBaseController_AllowsOrganizerAdmin_AndRestrictsDeleteToAdmin()
        {
            var classAttr = typeof(KnowledgeBaseController).GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(classAttr);
            var allowedRoles = (classAttr!.Roles ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Contains("Organizer", allowedRoles);
            Assert.Contains("Admin", allowedRoles);
            Assert.DoesNotContain("Debater", allowedRoles);

            var adminOnlyMethods = new[]
            {
                nameof(KnowledgeBaseController.DeleteSource),
                nameof(KnowledgeBaseController.DeleteFact),
            };
            foreach (var name in adminOnlyMethods)
            {
                var method = typeof(KnowledgeBaseController).GetMethod(name);
                Assert.NotNull(method);
                var attr = method!.GetCustomAttribute<AuthorizeAttribute>();
                Assert.NotNull(attr);
                Assert.Equal("Admin", attr!.Roles);
            }

            var tier2AndAdminMethods = new[]
            {
                nameof(KnowledgeBaseController.UpdateFact),
                nameof(KnowledgeBaseController.UpdateFactStatus),
                nameof(KnowledgeBaseController.BatchUpdateFactStatus),
            };
            foreach (var name in tier2AndAdminMethods)
            {
                var method = typeof(KnowledgeBaseController).GetMethod(name);
                Assert.NotNull(method);
                var attr = method!.GetCustomAttribute<AuthorizeAttribute>();
                Assert.NotNull(attr);
                Assert.Equal("Organizer,Admin", attr!.Roles);
            }
        }

        [Fact]
        public async Task KnowledgeBaseController_CreateSource_BlocksTier1Organizer_AndAllowsTier2WithOwnership()
        {
            var options = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase($"kb-tier-test-{Guid.NewGuid()}")
                .Options;
            await using var db = new SystemDbContext(options);
            db.Users.AddRange(
                new User
                {
                    UserId = 601,
                    Email = "unverified@adpp.test",
                    FullName = "Unverified Org",
                    PasswordHash = "hash",
                    OrganizerVerificationStatus = OrganizerVerificationStatuses.Unverified,
                    CanJudgeMatches = false,
                },
                new User
                {
                    UserId = 602,
                    Email = "verified@adpp.test",
                    FullName = "Verified Org",
                    PasswordHash = "hash",
                    OrganizerVerificationStatus = OrganizerVerificationStatuses.Verified,
                    CanJudgeMatches = false,
                });
            await db.SaveChangesAsync();

            var handler = new FakeHttpMessageHandler
            {
                StatusToReturn = HttpStatusCode.Created,
                ResponseBody = "{\"source_id\":\"11111111-1111-1111-1111-111111111111\",\"status\":\"approved\",\"created_facts\":1}"
            };
            var svc = new KnowledgeBaseService(new FakeFactory(handler), NullLogger<KnowledgeBaseService>.Instance);

            KnowledgeBaseController BuildController(int userId) => new(svc, db)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        {
                            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                            new Claim(ClaimTypes.Role, "Organizer")
                        }, "Bearer"))
                    }
                }
            };

            var req1 = new CreateKnowledgeSourceRequest
            {
                Topic = "education",
                Title = "Tier 1 Source",
                RawText = "Mot su kien hop le.",
                AutoApprove = true
            };
            var resTier1 = await BuildController(601).CreateSource(req1, CancellationToken.None) as ObjectResult;
            Assert.NotNull(resTier1);
            Assert.Equal(403, resTier1!.StatusCode);

            var req2 = new CreateKnowledgeSourceRequest
            {
                Topic = "education",
                Title = "Tier 2 Source",
                RawText = "Mot su kien hop le.",
                AutoApprove = true
            };
            var resTier2 = await BuildController(602).CreateSource(req2, CancellationToken.None) as ObjectResult;
            Assert.NotNull(resTier2);
            Assert.Equal(201, resTier2!.StatusCode);
            Assert.Equal(602, req2.CreatedByUserId);
            Assert.Contains("\"created_by_user_id\":602", handler.LastBody);
            Assert.Contains("\"auto_approve\":false", handler.LastBody);
        }
    }
}

