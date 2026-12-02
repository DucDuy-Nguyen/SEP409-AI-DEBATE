using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SystemService.BLL.Services.Terms
{
    /// <summary>
    /// The terms users agree to, kept as Markdown in Resources/Terms (embedded). To publish a change: edit the file and
    /// raise its Version here. Everyone must then agree again (organizers before creating or submitting a competition,
    /// participants before entering one).
    /// </summary>
    public static class TermsCatalog
    {
        public const string Participant = "PARTICIPANT";
        public const string Organizer = "ORGANIZER";

        public sealed record TermsDocument(string Type, string Version, DateTime EffectiveDate, string Title, string Content);

        private static readonly Dictionary<string, (string Version, DateTime Effective, string Resource)> Sources = new()
        {
            [Participant] = ("2026-12-02", new DateTime(2026, 12, 2), "Terms.participant.md"),
            [Organizer] = ("2026-12-02", new DateTime(2026, 12, 2), "Terms.organizer.md"),
        };

        private static readonly Lazy<Dictionary<string, TermsDocument>> Documents = new(() =>
            Sources.ToDictionary(s => s.Key, s =>
            {
                var content = Read(s.Value.Resource);
                var title = content.Split('\n').FirstOrDefault(l => l.StartsWith("# "))?[2..].Trim() ?? s.Key;
                return new TermsDocument(s.Key, s.Value.Version, s.Value.Effective, title, content);
            }));

        public static IReadOnlyCollection<string> Types => Sources.Keys;

        /// <summary>The canonical type (PARTICIPANT / ORGANIZER), or null when unknown.</summary>
        public static string? Normalize(string? type)
        {
            var t = type?.Trim().ToUpperInvariant();
            return t == "ORGANISER" ? Organizer : (t != null && Sources.ContainsKey(t) ? t : null);
        }

        public static TermsDocument Get(string type) => Documents.Value[type];

        public static string CurrentVersion(string type) => Sources[type].Version;

        private static string Read(string resource)
        {
            using var stream = typeof(TermsCatalog).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing embedded terms '{resource}'.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Replace("\r\n", "\n");
        }
    }

    public static class TermsErrorCodes
    {
        /// <summary>The organizer has not agreed to the current organizer terms.</summary>
        public const string OrganizerTermsRequired = "ORGANIZER_TERMS_REQUIRED";
        /// <summary>The participant has not agreed to the current participant terms for this competition.</summary>
        public const string ParticipantTermsRequired = "PARTICIPANT_TERMS_REQUIRED";
    }
}
