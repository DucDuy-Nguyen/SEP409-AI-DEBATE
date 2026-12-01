using System;
using System.Linq;
using System.Security.Cryptography;

namespace SystemService.DAL.Entities.Identity
{
    /// <summary>
    /// The public id shown on a user's profile and used to invite them (e.g. "k7m2p"):
    /// 5 lowercase characters with at least one letter and one digit, no pattern.
    /// Characters easy to mix up when read aloud or typed (0/o, 1/l/i) are left out.
    /// </summary>
    public static class UserCodes
    {
        public const int Length = 5;
        public const string Letters = "abcdefghjkmnpqrstuvwxyz";
        public const string Digits = "23456789";
        private const string Alphabet = Letters + Digits;

        public static string Generate()
        {
            while (true)
            {
                var chars = new char[Length];
                for (int i = 0; i < Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
                var code = new string(chars);
                if (IsValid(code)) return code;
            }
        }

        /// <summary>Lower-cases and trims what a user typed ("AB12C " -> "ab12c").</summary>
        public static string? Normalize(string? input)
            => string.IsNullOrWhiteSpace(input) ? null : input.Trim().ToLowerInvariant();

        public static bool IsValid(string? code)
            => code != null && code.Length == Length
               && code.All(c => Alphabet.Contains(c))
               && code.Any(char.IsLetter) && code.Any(char.IsDigit);
    }
}
