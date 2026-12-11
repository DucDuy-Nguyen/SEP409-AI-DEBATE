using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace SystemService.BLL.DTOs.Competition.Judge
{
    /// <summary>POST api/competitions/{id}/judges/invite: the owner puts people on the panel by their personal email.</summary>
    public sealed class InviteJudgesRequest
    {
        public List<InviteJudgeItem> Judges { get; set; } = new();

        /// <summary>Origin of the FE page, for the set-password link (must be an allowed origin; default: the configured one).</summary>
        public string? FrontendOrigin { get; set; }
    }

    public sealed class InviteJudgeItem
    {
        public string? Email { get; set; }

        /// <summary>Required when the email has no account yet (the name of the account created).</summary>
        public string? FullName { get; set; }
    }

    public static class InviteJudgeOutcomes
    {
        /// <summary>No account had this email: a JudgeOnly account was created and a set-password link sent.</summary>
        public const string AccountCreated = "AccountCreated";
        /// <summary>An existing account was put on the panel (a locked JudgeOnly account is reopened).</summary>
        public const string Added = "Added";
        /// <summary>Already on the panel; a JudgeOnly account without a password gets a new set-password link.</summary>
        public const string AlreadyJudge = "AlreadyJudge";
        public const string Failed = "Failed";
    }

    public sealed class InviteJudgeResult
    {
        public string Email { get; set; } = string.Empty;
        /// <summary>See InviteJudgeOutcomes.</summary>
        public string Outcome { get; set; } = string.Empty;
        public string? Message { get; set; }
        public int? UserId { get; set; }
        public string? FullName { get; set; }
        /// <summary>A set-password link was emailed (accounts that have not set their password yet).</summary>
        public bool SetupLinkSent { get; set; }

        /// <summary>The Excel row this judge came from (invite by file only).</summary>
        public int? Row { get; set; }
    }

    public sealed class InviteJudgesResponse
    {
        public int CompetitionId { get; set; }
        public List<InviteJudgeResult> Results { get; set; } = new();
    }

    /// <summary>GET api/judge-accounts/setup?token=: who the link is for, so the page can greet them.</summary>
    public sealed class JudgeSetupInfoResponse
    {
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;

        /// <summary>Every competition this judge is on the panel of (one person may judge several), soonest first.</summary>
        public List<JudgeCompetitionItem> Competitions { get; set; } = new();
    }

    public sealed class JudgeCompetitionItem
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        /// <summary>Who invited them: the competition's organizer.</summary>
        public string OrganizerName { get; set; } = string.Empty;
    }

    /// <summary>POST api/judge-accounts/setup: the invited judge sets their password with the emailed link.</summary>
    public sealed class CompleteJudgeSetupRequest
    {
        [Required(ErrorMessage = "Token is required.")]
        public string Token { get; set; } = null!;

        [Required(ErrorMessage = "New password is required.")]
        [MinLength(8, ErrorMessage = "Password must be at least 8 characters.")]
        public string NewPassword { get; set; } = null!;
    }
}
