using System;

namespace SystemService.BLL.DTOs.Debate
{
    public class PublicDebateRoomDto
    {
        public int SessionId { get; set; }
        public string? RoomCode { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Topic { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string? Difficulty { get; set; }
        public string Mode { get; set; } = "1v1";
        public bool IsTeamDebate { get; set; }
        public bool IsPublic { get; set; } = true;
        public int MaxParticipants { get; set; }
        public int ParticipantCount { get; set; }
        public int ProCount { get; set; }
        public int ConCount { get; set; }
        public int SeatsPerSide { get; set; }
        public int RoundDurationSeconds { get; set; }
        public int TurnTimeLimitSeconds { get; set; }
        public string Status { get; set; } = "Waiting";
        public int HostUserId { get; set; }
        public string HostName { get; set; } = string.Empty;
        /// <summary>Public id of the user (e.g. "47th5"), shown instead of the numeric id.</summary>
        public string? HostUserCode { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

