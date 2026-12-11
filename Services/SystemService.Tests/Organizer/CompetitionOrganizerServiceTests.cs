using SystemService.BLL.DTOs.Competition.Organizer;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Entities.Identity;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>Organiser page: judge panel, participants added by hand, review queue, and what an assigned judge may do.</summary>
    public class CompetitionOrganizerServiceTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly int _owner;
        private readonly int _lecturer;
        private readonly int _otherLecturer;

        public CompetitionOrganizerServiceTests()
        {
            _owner = AddUser("Owner", "Organizer");
            _lecturer = AddUser("Judge Lecturer", "Organizer", "JudgeOnly");
            _otherLecturer = AddUser("Other Lecturer", "Organizer", "JudgeOnly");
        }

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task AddJudge_OnlyTheOwner_OnlyJudgeAccounts_NotCompetitors_NoDuplicates()
        {
            int comp = AddCompetition("OpenRegistration");
            AddRegistration(comp, UserA, "Pending");

            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Service().AddJudgeAsync(comp, _lecturer, new() { UserId = _otherLecturer })).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddJudgeAsync(comp, _owner, new() { UserId = _owner })).Errors);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Service().AddJudgeAsync(comp, _owner, new())).Errors);
            Assert.Equal(CompetitionErrorCodes.NotFound, (await Service().AddJudgeAsync(comp, _owner, new() { Email = "nobody@test.local" })).Errors);
            Assert.Equal(CompetitionErrorCodes.NotFound, (await Service().AddJudgeAsync(comp, _owner, new() { UserCode = "zz99z" })).Errors);

            // Anyone active may judge, but not while registered in this competition
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddJudgeAsync(comp, _owner, new() { UserId = UserA })).Errors);

            var added = await Service().AddJudgeAsync(comp, _owner, new() { Email = $"{_lecturer}@test.local" });
            Assert.True(added.Success, added.Message);
            Assert.Equal((_lecturer, "Judge Lecturer"), (added.Data!.UserId, added.Data.FullName));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddJudgeAsync(comp, _owner, new() { UserId = _lecturer })).Errors);

            var mine = (await Service().GetManagedCompetitionsAsync(_lecturer)).Data!;
            var row = Assert.Single(mine);
            Assert.Equal((comp, "Judge", 1, 1), (row.CompetitionId, row.MyRole, row.JudgeCount, row.PendingRegistrations));
            Assert.Equal("Owner", Assert.Single((await Service().GetManagedCompetitionsAsync(_owner)).Data!).MyRole);

            // A debater account does not judge: judging needs its own judge account
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddJudgeAsync(comp, _owner, new() { UserId = UserB })).Errors);
        }

        [Fact]
        public async Task AssignedJudge_MayReview_OthersMayNot_AndRemovingTheJudgeHandsTheMatchBack()
        {
            int comp = AddCompetition("Ongoing");
            int match = AddMatch(comp, "Evaluating");
            int other = AddMatch(comp, "Completed");
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _lecturer })).Success);
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _otherLecturer })).Success);

            var assigned = await Tournament().AssignJudgeAsync(comp, match, _owner, _lecturer);
            Assert.True(assigned.Success, assigned.Message); // allowed while the match awaits review
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().AssignJudgeAsync(comp, other, _owner, _lecturer)).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().AssignJudgeAsync(comp, match, _owner, UserB)).Errors);

            Assert.True((await Tournament().GetReviewAsync(comp, match, _lecturer)).Success);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().GetReviewAsync(comp, match, _owner)).Errors); // the organiser does not score
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().GetReviewAsync(comp, match, _otherLecturer)).Errors);

            var queue = (await Service().GetMatchesToJudgeAsync(_lecturer, new())).Data!;
            var item = Assert.Single(queue);
            Assert.Equal((match, "Judge", true, "Learner A", "Learner B", "Judge Lecturer"),
                (item.MatchId, item.MyRole, item.CanFinalize, item.ProName, item.ConName, item.AssignedJudgeName));
            // another panel judge sees only the matches assigned to them
            Assert.Empty((await Service().GetMatchesToJudgeAsync(_otherLecturer, new())).Data!);
            Assert.Equal(match, Assert.Single((await Service().GetMatchesToJudgeAsync(_owner, new() { Status = "" })).Data!).MatchId); // Completed is not open
            Assert.Single((await Service().GetMatchesToJudgeAsync(_owner, new() { Status = "Completed" })).Data!);
            Assert.Equal(1, (await Service().GetManagedCompetitionsAsync(_lecturer)).Data![0].MatchesAwaitingReview);

            var removed = await Service().RemoveJudgeAsync(comp, _owner, _lecturer);
            Assert.True(removed.Success, removed.Message);
            using (var context = _harness.CreateContext())
            {
                Assert.Null(context.CompetitionMatches.Single(m => m.CompetitionMatchId == match).AssignedJudgeUserId);
            }
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().GetReviewAsync(comp, match, _lecturer)).Errors);
            Assert.Equal(CompetitionErrorCodes.NotFound, (await Service().RemoveJudgeAsync(comp, _owner, _lecturer)).Errors);
        }

        [Fact]
        public async Task AssignJudge_ToTheOwner_ClearsTheAssignment()
        {
            int comp = AddCompetition("Ongoing");
            int match = AddMatch(comp, "Ready");
            Assert.True((await Tournament().AssignJudgeAsync(comp, match, _owner, _lecturer)).Success);
            Assert.True((await Tournament().AssignJudgeAsync(comp, match, _owner, _owner)).Success);
            using var context = _harness.CreateContext();
            Assert.Null(context.CompetitionMatches.Single(m => m.CompetitionMatchId == match).AssignedJudgeUserId);
        }

        [Fact]
        public async Task AddParticipant_ApprovesAtOnce_WithinCapacity_BeforeTheBracket()
        {
            int comp = AddCompetition("OpenRegistration", maxParticipants: 2);
            AddRegistration(comp, UserA, "Rejected");
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _lecturer })).Success);

            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Service().AddParticipantAsync(comp, _lecturer, new() { UserId = UserB })).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddParticipantAsync(comp, _owner, new() { UserId = _lecturer })).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddParticipantAsync(comp, _owner, new() { UserId = _owner })).Errors);

            var a = await Service().AddParticipantAsync(comp, _owner, new() { UserId = UserA }); // reuses the rejected registration
            Assert.True(a.Success, a.Message);
            Assert.Equal(("Approved", _owner, "Added by the organizer."), (a.Data!.Status, a.Data.ReviewedBy, a.Data.Note));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddParticipantAsync(comp, _owner, new() { UserId = UserA })).Errors);
            string codeB;
            using (var ctx = _harness.CreateContext()) codeB = ctx.Users.Single(u => u.UserId == UserB).UserCode!;
            var b = await Service().AddParticipantAsync(comp, _owner, new() { UserCode = codeB.ToUpperInvariant(), Note = "Lớp 10A" }); // by public id
            Assert.True(b.Success, b.Message);
            Assert.Equal((UserB, codeB), (b.Data!.UserId, b.Data.UserCode));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddParticipantAsync(comp, _owner, new() { UserId = Outsider })).Errors); // full

            using (var context = _harness.CreateContext())
            {
                Assert.Equal(1, context.CompetitionRegistrations.Count(r => r.CompetitionId == comp && r.UserId == UserA));
                Assert.Equal(2, context.CompetitionRegistrations.Count(r => r.CompetitionId == comp && r.Status == "Approved"));
            }

            int team = AddCompetition("OpenRegistration", type: "TEAM");
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Service().AddParticipantAsync(team, _owner, new() { UserId = UserA })).Errors);
            int started = AddCompetition("Ongoing");
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddParticipantAsync(started, _owner, new() { UserId = UserA })).Errors);
            int bracketed = AddCompetition("RegistrationClosed");
            AddMatch(bracketed, "Ready");
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddParticipantAsync(bracketed, _owner, new() { UserId = Outsider })).Errors);
        }

        [Fact]
        public async Task Candidates_ForJudges_AreJudgeAccountsNotOnThePanel_OwnerOnly()
        {
            int comp = AddCompetition("OpenRegistration");
            AddRegistration(comp, UserA, "Approved");
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _otherLecturer })).Success);

            var judges = (await Service().SearchCandidatesAsync(comp, _owner, "judge", null, 20)).Data!;
            Assert.Equal(new[] { _lecturer }, judges.Select(c => c.UserId)); // debaters are not judge accounts
            var participants = (await Service().SearchCandidatesAsync(comp, _owner, "participant", "Learner", 20)).Data!;
            Assert.Equal(new[] { UserB }, participants.Select(c => c.UserId));

            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Service().SearchCandidatesAsync(comp, _lecturer, "judge", null, 20)).Errors);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Service().SearchCandidatesAsync(comp, _owner, "boss", null, 20)).Errors);
        }

        [Fact]
        public async Task OnlyTheAssignedJudge_PassesTheFinalizeCheck_AndScoredMatchesStayClosed()
        {
            int comp = AddCompetition("Ongoing");
            int match = AddMatch(comp, "Evaluating");
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _lecturer })).Success);
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _otherLecturer })).Success);
            Assert.True((await Tournament().AssignJudgeAsync(comp, match, _owner, _lecturer)).Success);

            var request = new SystemService.BLL.DTOs.Competition.Tournament.FinalizeMatchRequest(decisionType: "ACCEPT");
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().FinalizeMatchAsync(comp, match, _otherLecturer, request)).Errors);
            // The assigned judge gets past the permission check; the (unseeded) debate is not completed
            var byJudge = await Tournament().FinalizeMatchAsync(comp, match, _lecturer, request);
            Assert.Equal((CompetitionErrorCodes.Conflict, "Debate is not completed."), (byJudge.Errors, byJudge.Message));

            using (var context = _harness.CreateContext())
            {
                var pro = context.MatchParticipants.First(p => p.CompetitionMatchId == match);
                context.JudgeScores.Add(new JudgeScore { CompetitionMatchId = match, JudgeUserId = _lecturer, MatchParticipantId = pro.MatchParticipantId, CriteriaId = 1, Score = 4 });
                context.SaveChanges();
            }
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().AssignJudgeAsync(comp, match, _owner, _otherLecturer)).Errors);
            var removed = await Service().RemoveJudgeAsync(comp, _owner, _lecturer);
            Assert.True(removed.Success, removed.Message);
            using (var context = _harness.CreateContext())
            {
                Assert.Equal(_lecturer, context.CompetitionMatches.Single(m => m.CompetitionMatchId == match).AssignedJudgeUserId);
            }
        }

        [Fact]
        public async Task AdminsAndOrganizerTierAccounts_DoNotJudge_JudgeOnlyAccountsDo()
        {
            int comp = AddCompetition("OpenRegistration");
            int admin = AddUser("Platform Admin", "Admin");
            int organizer = AddUser("Organizer", "Organizer", "Verified");
            int judgeOnly = AddUser("Invited Judge", "Organizer", "JudgeOnly");

            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddJudgeAsync(comp, _owner, new() { UserId = admin })).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().AddJudgeAsync(comp, _owner, new() { UserId = organizer })).Errors); // organises only
            var candidates = (await Service().SearchCandidatesAsync(comp, _owner, "judge", null, 20)).Data!.Select(c => c.UserId).ToList();
            Assert.DoesNotContain(admin, candidates);
            Assert.DoesNotContain(organizer, candidates);
            Assert.Contains(judgeOnly, candidates);
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = judgeOnly })).Success);

            int match = AddMatch(AddCompetition("Ongoing"), "Ready");
            using (var context = _harness.CreateContext())
                comp = context.CompetitionMatches.Single(m => m.CompetitionMatchId == match).CompetitionId;
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().AssignJudgeAsync(comp, match, _owner, organizer)).Errors);
        }

        [Fact]
        public void TopicAndKnowledgeBaseWrites_AreAdminOnly()
        {
            static string? Roles(Type controller, string? method = null)
            {
                System.Reflection.MemberInfo member = method == null ? controller : controller.GetMethod(method)!;
                return member.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
                    .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles;
            }
            var topics = typeof(SystemService.Controllers.Debate.TopicsController);
            Assert.Equal("Admin", Roles(topics, "CreateTopic"));
            Assert.Equal("Admin", Roles(topics, "UpdateTopic"));
            Assert.Equal("Admin", Roles(topics, "DeleteTopic"));
            var kb = typeof(SystemService.Controllers.KnowledgeBaseController);
            Assert.Equal("Organizer,Admin", Roles(kb));
            Assert.Equal("Organizer,Admin", Roles(kb, "UpdateFactStatus"));
            Assert.Equal("Organizer,Admin", Roles(kb, "BatchUpdateFactStatus"));
            Assert.Equal("Admin", Roles(kb, "DeleteSource"));
            Assert.Equal("Admin", Roles(kb, "DeleteFact"));
        }

        [Theory]
        [InlineData("Draft", true)]
        [InlineData("OpenRegistration", true)]
        [InlineData("RegistrationClosed", true)]
        [InlineData("Ongoing", false)]
        [InlineData("Completed", false)]
        public async Task RemoveParticipant_WorksInTheSameStatesAsAdding(string status, bool allowed)
        {
            int comp = AddCompetition(status);
            AddRegistration(comp, UserA, "Approved");
            using var context = _harness.CreateContext();
            long id = context.CompetitionRegistrations.Single(r => r.CompetitionId == comp).RegistrationId;
            var registrations = new CompetitionRegistrationService(new CompetitionRegistrationRepository(context), new CompetitionRepository(context));

            var result = await registrations.RemoveParticipantAsync(comp, id, _owner,
                new SystemService.BLL.DTOs.Competition.Registration.UpdateRegistrationStatusRequest { Reason = "Vắng mặt" });

            Assert.Equal(allowed, result.Success);
            if (allowed) Assert.Equal("Cancelled", result.Data!.Status);
            else Assert.Equal(CompetitionErrorCodes.Conflict, result.Errors);
        }

        [Fact]
        public async Task RemoveParticipant_IsBlockedOnceTheBracketExists()
        {
            int comp = AddCompetition("RegistrationClosed");
            AddRegistration(comp, UserA, "Approved");
            AddMatch(comp, "Scheduled");
            using var context = _harness.CreateContext();
            long id = context.CompetitionRegistrations.Single(r => r.CompetitionId == comp).RegistrationId;
            var result = await new CompetitionRegistrationService(new CompetitionRegistrationRepository(context), new CompetitionRepository(context))
                .RemoveParticipantAsync(comp, id, _owner, new SystemService.BLL.DTOs.Competition.Registration.UpdateRegistrationStatusRequest { Reason = "x" });
            Assert.Equal(CompetitionErrorCodes.Conflict, result.Errors);
            Assert.Contains("Reset the bracket", result.Message);
        }

        [Fact]
        public async Task OwnerAndJudges_CannotRegister()
        {
            int comp = AddCompetition("OpenRegistration");
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _lecturer })).Success);
            using var context = _harness.CreateContext();
            var registrations = new CompetitionRegistrationService(new CompetitionRegistrationRepository(context), new CompetitionRepository(context));

            Assert.Equal(CompetitionErrorCodes.Conflict, (await registrations.RegisterAsync(comp, _lecturer)).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await registrations.RegisterAsync(comp, _owner)).Errors);
            Assert.True((await registrations.RegisterAsync(comp, UserA)).Success);
        }

        [Fact]
        public async Task AssignedJudge_MayRequestTheAiEvaluation_OtherJudgesMayNot()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            int comp = AddCompetition("Ongoing");
            int match = AddMatch(comp, "Ongoing", sessionId);
            Assert.True((await Tournament().AssignJudgeAsync(comp, match, _owner, _lecturer)).Success);
            var evaluator = new SystemService.Tests.Debate.DebateAiEvaluatorIntegrationTests.FakeEvaluatorClient();

            // Organizer and the match's judge see the scoring; anyone else (other panel judges too) only gets the thank-you
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _otherLecturer })).Success);
            const string hidden = SystemService.BLL.Services.Debate.Implementations.DebateService.CompetitionResultHiddenMessage;
            Assert.NotEqual(hidden, (await _harness.NewService(evaluator).EvaluateSessionAsync(_lecturer, sessionId)).Message);
            Assert.NotEqual(hidden, (await _harness.NewService(evaluator).EvaluateSessionAsync(_owner, sessionId)).Message);
            Assert.Equal(hidden, (await _harness.NewService(evaluator).EvaluateSessionAsync(_otherLecturer, sessionId)).Message);
            Assert.Equal(hidden, (await _harness.NewService(evaluator).EvaluateSessionAsync(UserA, sessionId)).Message); // a player
            Assert.Equal(hidden, (await _harness.NewService(evaluator).EvaluateSessionAsync(AddUser("Stranger", "Organizer"), sessionId)).Message);
        }

        [Fact]
        public async Task PanelJudge_SeesThePrivateBracket_AndTheirMatches_SoonestFirst_WithWatchableRooms()
        {
            int comp = AddCompetition("Ongoing");
            var now = DateTime.UtcNow;
            int evaluating = AddMatch(comp, "Evaluating");
            int later = AddMatch(comp, "Ready");
            int sooner = AddMatch(comp, "Scheduled");
            int live = AddMatch(comp, "Ongoing");
            int unscheduled = AddMatch(comp, "Ready");
            int notMine = AddMatch(comp, "Ready");
            Assert.True((await Service().AddJudgeAsync(comp, _owner, new() { UserId = _lecturer })).Success);
            using (var context = _harness.CreateContext())
            {
                context.Competitions.Single(c => c.CompetitionId == comp).IsPublic = false;
                foreach (var m in context.CompetitionMatches.Where(m => m.CompetitionId == comp && m.CompetitionMatchId != notMine))
                    m.AssignedJudgeUserId = _lecturer;
                context.CompetitionMatches.Single(m => m.CompetitionMatchId == later).ScheduledAt = now.AddHours(3);
                context.CompetitionMatches.Single(m => m.CompetitionMatchId == sooner).ScheduledAt = now.AddHours(1);
                context.CompetitionMatches.Single(m => m.CompetitionMatchId == notMine).AssignedJudgeUserId = _otherLecturer;
                // a bracket ends with a single final
                var final = new CompetitionRound { CompetitionId = comp, RoundNumber = 2, RoundName = "Final", Status = "Pending" };
                final.Matches.Add(new CompetitionMatch { CompetitionId = comp, MatchNumber = 1, Status = "Scheduled" });
                context.CompetitionRounds.Add(final);
                context.SaveChanges();
            }

            // the whole bracket, with every match's judge so the judge's own can be highlighted
            var bracket = await Tournament().GetBracketAsync(comp, default, _lecturer);
            Assert.True(bracket.Success, bracket.Message);
            var all = bracket.Data!.Rounds.SelectMany(r => r.Matches).ToList();
            Assert.Equal(7, all.Count);
            Assert.Equal(_otherLecturer, all.Single(m => m.MatchId == notMine).AssignedJudgeUserId);
            // a judge of another panel does not see a private competition
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().GetBracketAsync(comp, default, AddUser("Stranger", "Organizer", "JudgeOnly"))).Errors);

            var queue = (await Service().GetMatchesToJudgeAsync(_lecturer, new() { CompetitionId = comp })).Data!;
            Assert.Equal(new[] { live, sooner, later, unscheduled, evaluating }, queue.Select(m => m.MatchId));
            Assert.Equal(new[] { true, false, true, true, false }, queue.Select(m => m.CanWatch));
        }

        private CompetitionOrganizerService Service() => new(_harness.CreateContext());

        private CompetitionTournamentService Tournament() => new(_harness.CreateContext());

        private int AddUser(string name, string role, string? organizerStatus = null)
        {
            using var context = _harness.CreateContext();
            var user = new User { FullName = name, Email = "pending@test.local", IsActive = true, OrganizerVerificationStatus = organizerStatus ?? "None" };
            context.Users.Add(user);
            context.SaveChanges();
            user.Email = $"{user.UserId}@test.local";
            var r = context.Roles.FirstOrDefault(x => x.RoleName == role) ?? new Role { RoleName = role };
            context.UserRoles.Add(new UserRole { UserId = user.UserId, Role = r });
            context.SaveChanges();
            return user.UserId;
        }

        private int AddCompetition(string status, string type = "INDIVIDUAL", int? maxParticipants = null, int? owner = null)
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = $"Cup {status}", CreatedBy = owner ?? _owner, CompetitionType = type, Status = status,
                MaxParticipants = maxParticipants, RegistrationStart = now.AddDays(-1), RegistrationEnd = now.AddDays(1), StartDate = now.AddDays(2),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            return competition.CompetitionId;
        }

        private void AddRegistration(int competitionId, int userId, string status)
        {
            using var context = _harness.CreateContext();
            context.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = competitionId, UserId = userId, Status = status });
            context.SaveChanges();
        }

        /// <summary>A round-1 match, UserA PRO vs UserB CON, linked to a debate session id.</summary>
        private int AddMatch(int competitionId, string status, int? debateSessionId = null)
        {
            using var context = _harness.CreateContext();
            var round = context.CompetitionRounds.FirstOrDefault(r => r.CompetitionId == competitionId);
            if (round == null)
            {
                round = new CompetitionRound { CompetitionId = competitionId, RoundNumber = 1, RoundName = "Round 1", Status = "Ongoing" };
                context.CompetitionRounds.Add(round);
                context.SaveChanges();
            }
            var match = new CompetitionMatch
            {
                CompetitionId = competitionId, CompetitionRoundId = round.CompetitionRoundId, MatchNumber = 1, Status = status,
                DebateSessionId = debateSessionId ?? 500 + context.CompetitionMatches.Count(),
            };
            match.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
            match.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
            context.CompetitionMatches.Add(match);
            context.SaveChanges();
            return match.CompetitionMatchId;
        }
    }
}
