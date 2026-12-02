using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.KnowledgeBase
{
    /// <summary>A topic of the evidence bank and how many approved pieces of evidence it has.</summary>
    public class EvidenceTopicDto
    {
        /// <summary>education | technology | environment | society</summary>
        public string Code { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    /// <summary>One piece of evidence, with where it comes from and the link to read the original article.</summary>
    public class EvidenceItemDto
    {
        public Guid FactId { get; set; }
        public string Topic { get; set; } = string.Empty;
        public string TopicLabel { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string? Citation { get; set; }
        /// <summary>The newspaper / site, e.g. "VnExpress".</summary>
        public string? Publisher { get; set; }
        /// <summary>The original article, opened in a new tab.</summary>
        public string? Url { get; set; }
        public DateOnly? PublishedDate { get; set; }
        /// <summary>Similarity 0..1 in a search by meaning; null in a keyword search.</summary>
        public double? Score { get; set; }
        public bool IsSaved { get; set; }
        /// <summary>Set in the saved list.</summary>
        public DateTime? SavedAt { get; set; }
    }

    public class EvidenceSearchResult
    {
        public List<EvidenceItemDto> Items { get; set; } = new();
        /// <summary>Number of matches in a keyword search; null in a search by meaning (ranked, not counted).</summary>
        public int? Total { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        /// <summary>keyword | semantic</summary>
        public string Mode { get; set; } = "keyword";
        public bool HasMore { get; set; }
    }

    /// <summary>Evidence suggested for the motion of a practice session (the panel in the debate room).</summary>
    public class SessionEvidenceSuggestions
    {
        public int SessionId { get; set; }
        public string Motion { get; set; } = string.Empty;
        /// <summary>The evidence topic searched, or null when the motion's category has none (all topics searched).</summary>
        public string? Topic { get; set; }
        public string Query { get; set; } = string.Empty;
        public List<EvidenceItemDto> Items { get; set; } = new();
    }

    public class SaveEvidenceRequest
    {
        public Guid FactId { get; set; }
    }
}
