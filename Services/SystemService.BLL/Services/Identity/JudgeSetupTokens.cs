using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SystemService.BLL.Services.Identity
{
    /// <summary>
    /// The set-password link of a JudgeOnly account: "{userId}.{expiresUnix}.{signature}", signed with HMAC-SHA256 over
    /// the user's current PasswordHash. Nothing is stored: setting the password changes the hash, which spends every link
    /// sent before (one use), and a link expires after <see cref="Lifetime"/>.
    /// </summary>
    public static class JudgeSetupTokens
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromHours(72);
        private static readonly long MaxUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

        public static string Create(int userId, string? passwordHash, string signingKey, DateTime nowUtc)
        {
            long expires = new DateTimeOffset(nowUtc.Add(Lifetime), TimeSpan.Zero).ToUnixTimeSeconds();
            return $"{userId}.{expires}.{Sign(userId, expires, passwordHash, signingKey)}";
        }

        /// <summary>The user id the token names, if it is well formed and not expired (the signature is checked by <see cref="Matches"/>).</summary>
        public static bool TryRead(string? token, DateTime nowUtc, out int userId)
        {
            userId = 0;
            var parts = token?.Trim().Split('.');
            if (parts is not { Length: 3 }
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out userId)
                || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long expires)
                || expires > MaxUnixSeconds)
                return false;
            return DateTimeOffset.FromUnixTimeSeconds(expires).UtcDateTime > nowUtc;
        }

        /// <summary>The token was signed for this user and their current password hash.</summary>
        public static bool Matches(string token, int userId, string? passwordHash, string signingKey)
        {
            var parts = token.Trim().Split('.');
            if (parts.Length != 3 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long expires))
                return false;
            var expected = Encoding.ASCII.GetBytes(Sign(userId, expires, passwordHash, signingKey));
            var actual = Encoding.ASCII.GetBytes(parts[2]);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }

        private static string Sign(int userId, long expires, string? passwordHash, string signingKey)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("judge-setup:" + signingKey));
            var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{userId}:{expires}:{passwordHash ?? "-"}"));
            return Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
