using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Judge;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>
    /// Judges invited by email. An email without an account gets a JudgeOnly account (role Organizer, status JudgeOnly):
    /// no password until the person sets one with the emailed link; it can only judge the matches it is assigned, and it
    /// is locked a few days after its last competition ends. An email that already has an account is put on the panel as is.
    /// </summary>
    public interface IJudgeAccountService
    {
        Task<ApiResponse<InviteJudgesResponse>> InviteAsync(int competitionId, int actorId, InviteJudgesRequest request, CancellationToken ct = default);

        /// <summary>The same invitation from an Excel file (columns: full name, email; see JudgeInviteExcel). Each result carries its row.</summary>
        Task<ApiResponse<InviteJudgesResponse>> InviteFromExcelAsync(int competitionId, int actorId, Stream file, string? frontendOrigin,
            CancellationToken ct = default);

        Task<ApiResponse<JudgeSetupInfoResponse>> GetSetupInfoAsync(string? token, CancellationToken ct = default);

        Task<ApiResponse<object>> CompleteSetupAsync(CompleteJudgeSetupRequest request, CancellationToken ct = default);

        /// <summary>Locks the JudgeOnly accounts whose competitions all ended at least LockAfter ago. Returns how many.</summary>
        Task<int> LockFinishedJudgeAccountsAsync(DateTime nowUtc, CancellationToken ct = default);
    }
}
