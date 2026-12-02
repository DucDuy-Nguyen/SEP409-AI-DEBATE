using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Competition
{
    /// <summary>A paper the organizer attaches for the admin review (permit, plan, sponsor letter…). The file is in IMediaStorage.</summary>
    public class CompetitionDocument
    {
        public long CompetitionDocumentId { get; set; }
        public int CompetitionId { get; set; }
        public int UploadedBy { get; set; }
        /// <summary>Kind of paper (CompetitionDocumentTypes); OTHER until the list is settled.</summary>
        public string DocumentType { get; set; } = null!;
        /// <summary>The name of the uploaded file, shown and used for downloads (never a storage path).</summary>
        public string FileName { get; set; } = null!;
        public string ContentType { get; set; } = null!;
        public long SizeBytes { get; set; }
        /// <summary>Server-made key in IMediaStorage.</summary>
        public string StorageKey { get; set; } = null!;
        public string? Note { get; set; }
        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

        public Competition Competition { get; set; } = null!;
        public User Uploader { get; set; } = null!;
    }
}
