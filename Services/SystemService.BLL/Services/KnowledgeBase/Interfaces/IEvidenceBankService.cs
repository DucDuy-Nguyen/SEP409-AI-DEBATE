using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.KnowledgeBase;

namespace SystemService.BLL.Services.KnowledgeBase.Interfaces
{
    /// <summary>Evidence bank (Ngân hàng dẫn chứng): approved evidence with its source, for every signed-in user.</summary>
    public interface IEvidenceBankService
    {
        Task<ApiResponse<List<EvidenceTopicDto>>> GetTopicsAsync(CancellationToken ct = default);

        Task<ApiResponse<EvidenceSearchResult>> SearchAsync(
            int userId, string? topic, string? query, string? mode, int page, int pageSize, CancellationToken ct = default);

        Task<ApiResponse<SessionEvidenceSuggestions>> GetSessionSuggestionsAsync(
            int userId, int sessionId, string? query, int limit, CancellationToken ct = default);

        Task<ApiResponse<EvidenceSearchResult>> ListSavedAsync(
            int userId, string? topic, int page, int pageSize, CancellationToken ct = default);

        Task<ApiResponse<EvidenceItemDto>> SaveAsync(int userId, Guid factId, CancellationToken ct = default);

        Task<ApiResponse<object>> RemoveSavedAsync(int userId, Guid factId, CancellationToken ct = default);
    }
}
