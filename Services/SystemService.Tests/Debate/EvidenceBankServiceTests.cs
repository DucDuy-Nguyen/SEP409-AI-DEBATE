using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Services.KnowledgeBase.Implementations;
using SystemService.DAL.Entities.Debate.Enums;
using Xunit;
using static SystemService.Tests.Debate.ApiResponseAssert;
using static SystemService.Tests.Debate.DebateTestHarness;

namespace SystemService.Tests.Debate
{
    public class EvidenceBankServiceTests : IDisposable
    {
        private const string FactA = "11111111-1111-1111-1111-111111111111";
        private const string FactB = "22222222-2222-2222-2222-222222222222";

        private readonly DebateTestHarness _harness = new();
        private readonly FakeEvaluator _evaluator = new();

        public void Dispose() => _harness.Dispose();

        private EvidenceBankService Service() =>
            new(new FakeFactory(_evaluator), _harness.CreateContext(), NullLogger<EvidenceBankService>.Instance);

        private static string Fact(string id, string topic = "education") =>
            $"{{\"id\":\"{id}\",\"topic\":\"{topic}\",\"content\":\"Content {id[..4]}\",\"citation\":\"VnExpress - https://vnexpress.net/{id[..4]}.html\"," +
            $"\"publisher\":\"VnExpress\",\"url\":\"https://vnexpress.net/{id[..4]}.html\",\"published_date\":\"2024-03-01\",\"score\":0.81}}";

        private static string Page(params string[] facts) =>
            $"{{\"items\":[{string.Join(",", facts)}],\"total\":{facts.Length},\"page\":1,\"page_size\":20,\"mode\":\"keyword\",\"has_more\":false}}";

        [Fact]
        public async Task Topics_ListsEveryTopicWithItsCount_IncludingEnvironment()
        {
            _evaluator.Respond("rag/evidence-bank/topics", "{\"items\":[{\"topic\":\"education\",\"count\":3},{\"topic\":\"environment\",\"count\":2}]}");

            var topics = Succeeds(await Service().GetTopicsAsync());

            Assert.Equal(new[] { ("education", "Giáo dục", 3), ("technology", "Công nghệ", 0), ("environment", "Môi trường", 2), ("society", "Xã hội", 0) },
                topics.Select(t => (t.Code, t.Label, t.Count)));
        }

        [Fact]
        public async Task Search_NormalizesTheVietnameseTopic_ForwardsTheQuery_AndFlagsWhatTheUserSaved()
        {
            _evaluator.Respond("rag/evidence-bank/facts?", Page(Fact(FactA), Fact(FactB)));
            _evaluator.Respond($"rag/evidence-bank/facts/{FactA}", Fact(FactA));
            Succeeds(await Service().SaveAsync(UserA, Guid.Parse(FactA)));

            var result = Succeeds(await Service().SearchAsync(UserA, "Giáo dục", "học phí", "semantic", 1, 20));

            var url = _evaluator.Requests.Last();
            Assert.Contains("mode=semantic", url);
            Assert.Contains("topic=education", url);
            Assert.Contains("q=" + Uri.EscapeDataString("học phí"), url);
            Assert.Equal(new[] { true, false }, result.Items.Select(i => i.IsSaved));
            var first = result.Items[0];
            Assert.Equal(("VnExpress", "https://vnexpress.net/1111.html", "Giáo dục", new DateOnly(2024, 3, 1)),
                (first.Publisher, first.Url, first.TopicLabel, first.PublishedDate!.Value));
        }

        [Fact]
        public async Task Search_RejectsBadInput_WithoutCallingTheEvaluator()
        {
            FailsWith(await Service().SearchAsync(UserA, "Thể thao", null, null, 1, 20), EvidenceBankErrorCodes.InvalidRequest);
            FailsWith(await Service().SearchAsync(UserA, null, null, "semantic", 1, 20), EvidenceBankErrorCodes.InvalidRequest);
            FailsWith(await Service().SearchAsync(UserA, null, "x", "fuzzy", 1, 20), EvidenceBankErrorCodes.InvalidRequest);
            Assert.Empty(_evaluator.Requests);
        }

        [Fact]
        public async Task EvaluatorDown_IsReportedAsUnavailable()
        {
            _evaluator.Respond("rag/evidence-bank/facts?", "{\"detail\":\"down\"}", HttpStatusCode.ServiceUnavailable);

            FailsWith(await Service().SearchAsync(UserA, null, "AI", null, 1, 20), EvidenceBankErrorCodes.Unavailable);
        }

        [Fact]
        public async Task ParameterRejectedByTheEvaluator_IsABadRequest_NotAnOutage()
        {
            _evaluator.Respond("rag/evidence-bank/facts?", "{\"detail\":[{\"msg\":\"bad\"}]}", HttpStatusCode.UnprocessableEntity);

            FailsWith(await Service().SearchAsync(UserA, null, "AI", null, 1, 20), EvidenceBankErrorCodes.InvalidRequest);
        }

        [Fact]
        public async Task Save_KeepsACopy_IsIdempotent_AndCanBeRemoved()
        {
            _evaluator.Respond($"rag/evidence-bank/facts/{FactA}", Fact(FactA, "environment"));

            var saved = Succeeds(await Service().SaveAsync(UserA, Guid.Parse(FactA)));
            var again = Succeeds(await Service().SaveAsync(UserA, Guid.Parse(FactA)));

            Assert.True(saved.IsSaved);
            Assert.Equal(saved.FactId, again.FactId);
            Assert.Single(_evaluator.Requests); // the second save does not ask the evaluator again
            var list = Succeeds(await Service().ListSavedAsync(UserA, "environment", 1, 20));
            Assert.Equal(("Content 1111", "Môi trường", 1), (Assert.Single(list.Items).Content, list.Items[0].TopicLabel, list.Total));
            Assert.Empty(Succeeds(await Service().ListSavedAsync(UserB, null, 1, 20)).Items); // per user

            Succeeds(await Service().RemoveSavedAsync(UserA, Guid.Parse(FactA)));
            FailsWith(await Service().RemoveSavedAsync(UserA, Guid.Parse(FactA)), EvidenceBankErrorCodes.NotFound);
        }

        [Fact]
        public async Task Save_UnknownOrUnapprovedFact_IsNotFound()
        {
            _evaluator.Respond($"rag/evidence-bank/facts/{FactB}", "{\"detail\":\"not found\"}", HttpStatusCode.NotFound);

            FailsWith(await Service().SaveAsync(UserA, Guid.Parse(FactB)), EvidenceBankErrorCodes.NotFound);
            using var context = _harness.CreateContext();
            Assert.Empty(context.SavedEvidence);
        }

        [Fact]
        public async Task Suggestions_SearchTheMotionByMeaning_InTheMotionsTopic_ForAPlayerOfThePracticeSession()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            string motion;
            using (var context = _harness.CreateContext())
                motion = context.DebateSessions.Include(s => s.Topic).Single(s => s.DebateSessionId == sessionId).Topic.Title;
            _evaluator.Respond("rag/evidence-bank/facts?", Page(Fact(FactA)));

            var result = Succeeds(await Service().GetSessionSuggestionsAsync(UserB, sessionId, null, 5));

            Assert.Equal((motion, "education", motion), (result.Motion, result.Topic, result.Query));
            Assert.Single(result.Items);
            var url = _evaluator.Requests.Single();
            Assert.Contains("mode=semantic", url);
            Assert.Contains("topic=education", url);
            Assert.Contains("page_size=5", url);
        }

        [Fact]
        public async Task Suggestions_FallBackToEveryTopic_WhenTheMotionsTopicHasNothing()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            _evaluator.Respond("topic=education", Page());
            _evaluator.Respond("rag/evidence-bank/facts?", Page(Fact(FactB, "technology")));

            var result = Succeeds(await Service().GetSessionSuggestionsAsync(UserA, sessionId, "điện thoại", 5));

            Assert.Null(result.Topic);
            Assert.Equal("điện thoại", result.Query);
            Assert.Equal(2, _evaluator.Requests.Count);
            Assert.DoesNotContain("topic=", _evaluator.Requests[1]);
        }

        [Fact]
        public async Task Suggestions_AreForThePlayersOnly_AndNeverInACompetitionMatch()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);

            FailsWith(await Service().GetSessionSuggestionsAsync(Outsider, sessionId, null, 5), EvidenceBankErrorCodes.NotParticipant);
            FailsWith(await Service().GetSessionSuggestionsAsync(UserA, 999_999, null, 5), EvidenceBankErrorCodes.NotFound);

            using (var context = _harness.CreateContext())
            {
                var now = DateTime.UtcNow;
                var competition = new SystemService.DAL.Entities.Competition.Competition
                {
                    Title = "Cup", CreatedBy = Outsider, CompetitionType = "INDIVIDUAL", Status = "Ongoing", MaxParticipants = 2,
                    RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
                };
                context.Competitions.Add(competition);
                context.SaveChanges();
                var round = new SystemService.DAL.Entities.Competition.CompetitionRound
                {
                    CompetitionId = competition.CompetitionId, RoundNumber = 1, RoundName = "Final", Status = "Ongoing",
                };
                context.CompetitionRounds.Add(round);
                context.SaveChanges();
                context.CompetitionMatches.Add(new SystemService.DAL.Entities.Competition.CompetitionMatch
                {
                    CompetitionId = competition.CompetitionId, CompetitionRoundId = round.CompetitionRoundId,
                    DebateSessionId = sessionId, MatchNumber = 1, Status = "InProgress",
                });
                context.SaveChanges();
            }

            FailsWith(await Service().GetSessionSuggestionsAsync(UserA, sessionId, null, 5), EvidenceBankErrorCodes.NotAllowedInCompetition);
            Assert.Empty(_evaluator.Requests);
        }

        // ---- fakes ----

        private sealed class FakeEvaluator : HttpMessageHandler
        {
            private readonly List<(string match, string body, HttpStatusCode status)> _routes = new();
            public List<string> Requests { get; } = new();

            /// <summary>First matching route wins (substring of the path + query).</summary>
            public void Respond(string urlContains, string body, HttpStatusCode status = HttpStatusCode.OK)
                => _routes.Add((urlContains, body, status));

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var url = request.RequestUri!.PathAndQuery.TrimStart('/');
                Requests.Add(url);
                var route = _routes.FirstOrDefault(r => url.Contains(r.match) || Uri.UnescapeDataString(url).Contains(r.match));
                if (route.match == null)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
                return Task.FromResult(new HttpResponseMessage(route.status)
                {
                    Content = new StringContent(route.body, Encoding.UTF8, "application/json"),
                });
            }
        }

        private sealed class FakeFactory : IHttpClientFactory
        {
            private readonly HttpClient _client;
            public FakeFactory(HttpMessageHandler handler) =>
                _client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:8000/") };
            public HttpClient CreateClient(string name) => _client;
        }
    }
}
