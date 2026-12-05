using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Context
{
    public class SystemDbContext : DbContext
    {
        public SystemDbContext(DbContextOptions<SystemDbContext> options) : base(options)
        {
        }

        public DbSet<User> Users { get; set; } = null!;
        public DbSet<Role> Roles { get; set; } = null!;
        public DbSet<UserRole> UserRoles { get; set; } = null!;
        public DbSet<RefreshToken> RefreshTokens { get; set; } = null!;

        public DbSet<Entities.Competition.Competition> Competitions { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionRegistration> CompetitionRegistrations { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionTeam> CompetitionTeams { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionTeamMember> CompetitionTeamMembers { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionJudge> CompetitionJudges { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionTeamRequest> CompetitionTeamRequests { get; set; } = null!;

        public DbSet<Entities.Payment.Wallet> Wallets { get; set; } = null!;
        public DbSet<Entities.Payment.WalletTransaction> WalletTransactions { get; set; } = null!;
        public DbSet<Entities.Payment.AiHintUsage> AiHintUsages { get; set; } = null!;
        public DbSet<Entities.Payment.CreditPackage> CreditPackages { get; set; } = null!;
        public DbSet<Entities.Payment.PaymentTransaction> PaymentTransactions { get; set; } = null!;
        public DbSet<Entities.Payment.CreditRule> CreditRules { get; set; } = null!;
        public DbSet<Entities.Payment.RewardClaim> RewardClaims { get; set; } = null!;
        public DbSet<Entities.Payment.ServicePackage> ServicePackages { get; set; } = null!;
        public DbSet<Entities.Payment.UserPackageEntitlement> UserPackageEntitlements { get; set; } = null!;
        public DbSet<Entities.Payment.PackageUsageTransaction> PackageUsageTransactions { get; set; } = null!;
        public DbSet<Entities.Payment.AdminEntitlementGrant> AdminEntitlementGrants { get; set; } = null!;
        
        public DbSet<Topic> Topics { get; set; } = null!;
        public DbSet<DebateFormat> DebateFormats { get; set; } = null!;
        public DbSet<DebateSession> DebateSessions { get; set; } = null!;
        public DbSet<DebateParticipant> DebateParticipants { get; set; } = null!;
        public DbSet<DebateRound> DebateRounds { get; set; } = null!;
        public DbSet<DebateRecording> DebateRecordings { get; set; } = null!;
        public DbSet<DebateIntegrityEvent> DebateIntegrityEvents { get; set; } = null!;
        public DbSet<Argument> Arguments { get; set; } = null!;
        public DbSet<DebateChallenge> DebateChallenges { get; set; } = null!;

        public DbSet<Entities.Competition.CompetitionRound> CompetitionRounds { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionMatch> CompetitionMatches { get; set; } = null!;
        public DbSet<Entities.Competition.MatchParticipant> MatchParticipants { get; set; } = null!;
        public DbSet<Entities.Competition.JudgeScore> JudgeScores { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionMatchCheckIn> CompetitionMatchCheckIns { get; set; } = null!;
        public DbSet<Entities.Competition.CompetitionDocument> CompetitionDocuments { get; set; } = null!;
        public DbSet<Entities.Competition.TournamentCertificate> TournamentCertificates { get; set; } = null!;

        public DbSet<DebateCriteria> DebateCriteria { get; set; } = null!;
        public DbSet<SystemService.DAL.Entities.Competition.CompetitionCriteriaWeight> CompetitionCriteriaWeights { get; set; } = null!;
        public DbSet<AIJudgement> AIJudgements { get; set; } = null!;
        public DbSet<SavedEvidence> SavedEvidence { get; set; } = null!;
        public DbSet<Entities.Notifications.Notification> Notifications { get; set; } = null!;
        public DbSet<Entities.Admin.AuditLog> AuditLogs { get; set; } = null!;
        public DbSet<Entities.Admin.MonitoringEvent> MonitoringEvents { get; set; } = null!;
        public DbSet<Entities.Identity.TermsAcceptance> TermsAcceptances { get; set; } = null!;
        public DbSet<Entities.Identity.OrganizerVerificationRequest> OrganizerVerificationRequests { get; set; } = null!;
        public DbSet<Entities.Identity.OrganizerVerificationDocument> OrganizerVerificationDocuments { get; set; } = null!;

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            foreach (var user in UsersNeedingCode())
                user.UserCode = NextFreeCode(code => Users.AsNoTracking().Any(u => u.UserCode == code));
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            foreach (var user in UsersNeedingCode())
            {
                string code;
                do code = NextFreeCode(_ => false);
                while (await Users.AsNoTracking().AnyAsync(u => u.UserCode == code, cancellationToken));
                user.UserCode = code;
            }
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private HashSet<string>? _codesInThisSave;

        /// <summary>
        /// Every new user gets a unique public code (UserCodes), whichever code path creates them,
        /// including users added through a navigation (DetectChanges runs first).
        /// Two saves racing for the same random code would hit the unique index; with ~26M codes this is left as a known, very rare case.
        /// </summary>
        private List<User> UsersNeedingCode()
        {
            ChangeTracker.DetectChanges();
            var entries = ChangeTracker.Entries<User>().ToList();
            _codesInThisSave = new HashSet<string>(entries.Select(e => e.Entity.UserCode).Where(c => !string.IsNullOrEmpty(c))!);
            return entries.Where(e => e.State == EntityState.Added && string.IsNullOrEmpty(e.Entity.UserCode)).Select(e => e.Entity).ToList();
        }

        private string NextFreeCode(System.Func<string, bool> takenInDatabase)
        {
            string code;
            do code = UserCodes.Generate();
            while (_codesInThisSave!.Contains(code) || takenInDatabase(code));
            _codesInThisSave.Add(code);
            return code;
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(SystemDbContext).Assembly);
        }
    }
}
