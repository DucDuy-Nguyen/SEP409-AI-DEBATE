using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;

namespace SystemService.BLL.Services.Debate.Interfaces
{
    public interface IDebateRecordingService
    {
        Task<ApiResponse<DebateRecordingDto>> UploadAsync(int userId, int sessionId, int argumentId, string kind, string? contentType,
            long length, Stream content, int? durationSeconds, CancellationToken ct = default);
        Task<ApiResponse<List<DebateRecordingDto>>> ListAsync(int userId, int sessionId, CancellationToken ct = default);
        Task<ApiResponse<RecordingContent>> OpenAsync(int userId, long recordingId, CancellationToken ct = default);
    }
}
