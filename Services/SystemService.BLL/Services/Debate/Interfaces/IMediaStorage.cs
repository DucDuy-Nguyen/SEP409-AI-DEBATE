using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SystemService.BLL.Services.Debate.Interfaces
{
    /// <summary>Where recordings live (local folder in development; a blob store can replace it).</summary>
    public interface IMediaStorage
    {
        Task SaveAsync(string key, Stream content, CancellationToken ct = default);
        /// <summary>Null when the object does not exist.</summary>
        Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default);
        Task DeleteAsync(string key, CancellationToken ct = default);
    }
}
