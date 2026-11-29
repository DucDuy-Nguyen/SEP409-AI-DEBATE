using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Services.Debate.Interfaces;

namespace SystemService.Services
{
    /// <summary>Recordings on the server disk under MediaStorage:RootPath (default App_Data/recordings). Keys are server-made.</summary>
    public sealed class FileSystemMediaStorage : IMediaStorage
    {
        private readonly string _root;

        public FileSystemMediaStorage(string root) => _root = Path.GetFullPath(root);

        private string PathOf(string key)
        {
            var full = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid media key.");
            return full;
        }

        public async Task SaveAsync(string key, Stream content, CancellationToken ct = default)
        {
            var path = PathOf(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await content.CopyToAsync(file, ct);
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
        {
            var path = PathOf(key);
            return Task.FromResult<Stream?>(File.Exists(path)
                ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
                : null);
        }

        public Task DeleteAsync(string key, CancellationToken ct = default)
        {
            var path = PathOf(key);
            if (File.Exists(path)) File.Delete(path);
            return Task.CompletedTask;
        }
    }
}
