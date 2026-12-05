using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SystemService.BLL.Services.Identity
{
    /// <summary>Validation, binary signature inspection, and URL helpers for user avatars.</summary>
    public static class UserAvatars
    {
        public const long MaxBytes = 50L * 1024 * 1024; // 50 MB
        public const long MaxPixels = 40_000_000L; // 40 MP decompression-bomb guard

        private static readonly Regex ManagedFileNameRegex =
            new("^[a-f0-9]{32}\\.(png|jpg|webp)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static readonly IReadOnlyDictionary<string, string> AllowedTypes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["image/png"] = ".png",
                ["image/jpeg"] = ".jpg",
                ["image/webp"] = ".webp",
            };

        public static string BuildUrl(int userId, string fileName) => $"/api/users/{userId}/avatar/{fileName}";

        public static string BuildStorageKey(int userId, string fileName) => $"avatars/{userId}/{fileName}";

        public static bool IsValidFileName(string? fileName)
            => !string.IsNullOrWhiteSpace(fileName) && ManagedFileNameRegex.IsMatch(fileName);

        public static bool TryGetContentType(string fileName, out string contentType)
        {
            if (fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            {
                contentType = "image/webp";
                return true;
            }
            if (fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                contentType = "image/png";
                return true;
            }
            if (fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            {
                contentType = "image/jpeg";
                return true;
            }

            contentType = "application/octet-stream";
            return false;
        }

        /// <summary>
        /// Parses a managed avatar URL ("/api/users/{userId}/avatar/{fileName}") into its IMediaStorage key.
        /// </summary>
        public static bool TryParseManagedKey(int userId, string? avatarUrl, out string key)
        {
            key = string.Empty;
            if (string.IsNullOrWhiteSpace(avatarUrl)) return false;

            var prefix = $"/api/users/{userId}/avatar/";
            var path = avatarUrl.Split('?')[0];
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;

            var fileName = path.Substring(prefix.Length);
            if (!IsValidFileName(fileName)) return false;

            key = BuildStorageKey(userId, fileName);
            return true;
        }

        /// <summary>Validates actual binary file signature (PNG, JPEG, WebP "RIFF....WEBP").</summary>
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

        /// <summary>
        /// Lightweight header-only dimension parser for PNG, WebP (VP8X/VP8/VP8L), and JPEG SOF frames
        /// to guard against decompression-bomb images exceeding MaxPixels.
        /// </summary>
        public static bool TryExtractDimensions(string mime, ReadOnlySpan<byte> data, out int width, out int height)
        {
            width = 0;
            height = 0;

            switch (mime.ToLowerInvariant())
            {
                case "image/png":
                    if (data.Length < 24) return false;
                    width = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
                    height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
                    return width > 0 && height > 0;

                case "image/webp":
                    if (data.Length < 30) return false;
                    // VP8X extended header
                    if (data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == 'X')
                    {
                        width = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
                        height = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
                        return width > 0 && height > 0;
                    }
                    // VP8 lossy keyframe
                    if (data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == ' ' && data.Length >= 30)
                    {
                        width = (data[26] | (data[27] << 8)) & 0x3FFF;
                        height = (data[28] | (data[29] << 8)) & 0x3FFF;
                        return width > 0 && height > 0;
                    }
                    // VP8L lossless
                    if (data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == 'L' && data.Length >= 25)
                    {
                        uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(21, 4));
                        width = (int)(bits & 0x3FFF) + 1;
                        height = (int)((bits >> 14) & 0x3FFF) + 1;
                        return width > 0 && height > 0;
                    }
                    return false;

                case "image/jpeg":
                    int i = 2;
                    while (i + 9 < data.Length)
                    {
                        if (data[i] != 0xFF) return false;
                        while (i < data.Length && data[i] == 0xFF) i++;
                        if (i >= data.Length) return false;
                        byte marker = data[i++];
                        if (marker == 0xD9 || marker == 0xDA) return false; // EOI or SOS
                        if (marker is >= 0xD0 and <= 0xD7 or 0x01) continue; // standalone markers
                        if (i + 2 > data.Length) return false;
                        int segLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i, 2));
                        if (segLen < 2 || i + segLen > data.Length) return false;

                        // SOF0..SOF3, SOF5..SOF7, SOF9..SOF11, SOF13..SOF15
                        if ((marker >= 0xC0 && marker <= 0xC3) ||
                            (marker >= 0xC5 && marker <= 0xC7) ||
                            (marker >= 0xC9 && marker <= 0xCB) ||
                            (marker >= 0xCD && marker <= 0xCF))
                        {
                            if (segLen < 7) return false;
                            height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + 3, 2));
                            width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + 5, 2));
                            return width > 0 && height > 0;
                        }
                        i += segLen;
                    }
                    return false;

                default:
                    return false;
            }
        }
    }
}
