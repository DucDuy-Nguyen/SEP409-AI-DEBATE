using System;
using System.Collections.Generic;

namespace SystemService.BLL.Services.Competition
{
    /// <summary>The cover image of a competition: accepted formats and the URL the front end shows it from.</summary>
    public static class CompetitionImages
    {
        public const long MaxBytes = 50L * 1024 * 1024;

        /// <summary>Content type -> stored extension.</summary>
        public static readonly IReadOnlyDictionary<string, string> AllowedTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["image/png"] = ".png",
            ["image/jpeg"] = ".jpg",
            ["image/webp"] = ".webp",
        };

        /// <summary>
        /// Null when there is no image. The version changes with every upload, so a browser never shows an old image
        /// for the same URL (the image endpoint lets it cache).
        /// </summary>
        public static string? UrlOf(int competitionId, string? imageKey, DateTime? imageUpdatedAt)
            => string.IsNullOrEmpty(imageKey)
                ? null
                : $"/api/competitions/{competitionId}/image?v={(imageUpdatedAt ?? DateTime.UnixEpoch).Ticks}";

        /// <summary>The content type comes from the client: check the file signature (PNG, JPEG, WebP "RIFF....WEBP").</summary>
        public static bool HasSignatureOf(string mime, ReadOnlySpan<byte> head)
        {
            static bool Starts(ReadOnlySpan<byte> h, int offset, params byte[] sig)
                => h.Length >= offset + sig.Length && h.Slice(offset, sig.Length).SequenceEqual(sig);
            return mime.ToLowerInvariant() switch
            {
                "image/png" => Starts(head, 0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
                "image/jpeg" => Starts(head, 0, 0xFF, 0xD8, 0xFF),
                "image/webp" => Starts(head, 0, 0x52, 0x49, 0x46, 0x46) && Starts(head, 8, 0x57, 0x45, 0x42, 0x50),
                _ => false,
            };
        }
    }
}
