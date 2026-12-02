using System;
using System.Collections.Generic;
using System.Linq;

namespace SystemService.BLL.Services.Competition.Review
{
    /// <summary>
    /// Settings of the competition review, from the "CompetitionReview" section of appsettings. Every value has a default,
    /// so the section may be left out.
    /// </summary>
    public sealed class CompetitionReviewOptions
    {
        public const string SectionName = "CompetitionReview";

        /// <summary>Working days (Mon–Fri, Vietnam time) the admins are expected to take. Shown to the organizer.</summary>
        public int ExpectedWorkingDays { get; set; } = 3;

        /// <summary>Days off (Tết, 30/4, 1/5, 2/9…) skipped like weekends, as Vietnam dates "yyyy-MM-dd". Set per year in appsettings.</summary>
        public List<DateTime> Holidays { get; set; } = new();

        public long MaxDocumentBytes { get; set; } = 10L * 1024 * 1024;

        public int MaxDocumentsPerCompetition { get; set; } = 10;

        /// <summary>
        /// Document types that must be attached before submitting (values of CompetitionDocumentTypes.All).
        /// Empty for now: the list of papers is decided later, and adding one here is enough to enforce it.
        /// </summary>
        public List<string> RequiredDocumentTypes { get; set; } = new();

        public IReadOnlyList<string> NormalizedRequiredTypes
            => RequiredDocumentTypes
                .Select(CompetitionDocumentTypes.Normalize)
                .Where(t => t != null)
                .Select(t => t!)
                .Distinct()
                .ToList();
    }

    /// <summary>
    /// The kinds of paper an organizer may attach. Labels are Vietnamese (shown as they are by the front end).
    /// Add a kind here when the list of required papers is settled.
    /// </summary>
    public static class CompetitionDocumentTypes
    {
        public const string Other = "OTHER";

        public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
        {
            ["ORGANIZER_PROFILE"] = "Hồ sơ đơn vị tổ chức",
            ["COMPETITION_PLAN"] = "Kế hoạch tổ chức giải",
            ["RULES"] = "Thể lệ giải",
            ["PERMISSION_LETTER"] = "Giấy phép / văn bản chấp thuận",
            ["SPONSOR_AGREEMENT"] = "Thỏa thuận tài trợ",
            [Other] = "Giấy tờ khác",
        };

        /// <summary>The canonical code, or null when unknown. Empty means OTHER.</summary>
        public static string? Normalize(string? type)
        {
            if (string.IsNullOrWhiteSpace(type)) return Other;
            var code = type.Trim().ToUpperInvariant();
            return All.ContainsKey(code) ? code : null;
        }

        public static string LabelOf(string code) => All.TryGetValue(code, out var label) ? label : code;
    }

    /// <summary>When the admins are expected to have decided.</summary>
    public static class ReviewSchedule
    {
        private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

        /// <summary>
        /// <paramref name="fromUtc"/> plus <paramref name="workingDays"/> working days, counted in Vietnam time and keeping
        /// the time of day. Saturday and Sunday are skipped, so a Friday submission is due on Wednesday (3 days) and a
        /// weekend submission counts from Monday.
        /// </summary>
        public static DateTime AddWorkingDays(DateTime fromUtc, int workingDays, IEnumerable<DateTime>? holidays = null)
        {
            var daysOff = new HashSet<DateTime>((holidays ?? Enumerable.Empty<DateTime>()).Select(d => d.Date));
            var local = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc) + VietnamOffset;
            var added = 0;
            while (added < Math.Max(0, workingDays))
            {
                local = local.AddDays(1);
                if (local.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !daysOff.Contains(local.Date)) added++;
            }
            return DateTime.SpecifyKind(local - VietnamOffset, DateTimeKind.Utc);
        }
    }
}
