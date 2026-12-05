using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Services.AI.Interfaces;

namespace SystemService.BLL.Services.AI.Implementations
{
    public sealed class GroqCustomMotionValidator : ICustomMotionValidator
    {
        private const string GroqChatCompletionsUrl = "https://api.groq.com/openai/v1/chat/completions";
        private const string DefaultModel = "openai/gpt-oss-120b";
        private static readonly TimeSpan GroqTimeout = TimeSpan.FromSeconds(6);

        private static readonly Regex RepeatedCharRegex = new(@"(.)\1{3,}", RegexOptions.Compiled);
        private static readonly Regex WordWithLettersRegex = new(@"[\p{L}]{2,}", RegexOptions.Compiled);
        private static readonly HashSet<char> Vowels = new(
            "aeiouyăâêôơưáàảãạắằẳẵặấầẩẫậéèẻẽẹếềểễệíìỉĩịóòỏõọốồổỗộớờởỡợúùủũụứừửữựýỳỷỹỵ".ToCharArray());

        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<GroqCustomMotionValidator> _logger;

        public GroqCustomMotionValidator(
            HttpClient httpClient,
            IConfiguration configuration,
            ILogger<GroqCustomMotionValidator> logger)
        {
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
        }

        public static MotionValidationResult ValidateHeuristic(string? rawMotion)
        {
            var text = (rawMotion ?? string.Empty).Trim();
            if (text.Length < 15)
            {
                return new MotionValidationResult(false,
                    "Kiến nghị tranh biện quá ngắn (tối thiểu 15 ký tự). Vui lòng nhập một vấn đề rõ ràng, ví dụ: \"Nên cấm sử dụng điện thoại thông minh trong trường học\".");
            }
            if (text.Length > 300)
            {
                return new MotionValidationResult(false,
                    "Kiến nghị tranh biện không được vượt quá 300 ký tự.");
            }
            if (RepeatedCharRegex.IsMatch(text))
            {
                return new MotionValidationResult(false,
                    "Kiến nghị chứa ký tự lặp vô nghĩa. Vui lòng nhập một câu/vấn đề tranh luận hợp lệ.");
            }

            var words = WordWithLettersRegex.Matches(text)
                .Select(m => m.Value.ToLowerInvariant())
                .ToList();
            if (words.Count < 4)
            {
                return new MotionValidationResult(false,
                    "Kiến nghị tranh biện cần ít nhất 4 từ có nghĩa (ví dụ: \"Nên bỏ bài tập về nhà cho học sinh tiểu học\").");
            }

            var distinctWords = words.Distinct().Count();
            if (distinctWords < 3)
            {
                return new MotionValidationResult(false,
                    "Kiến nghị bị lặp từ quá nhiều và chưa rõ ý. Vui lòng diễn đạt một vấn đề tranh luận hoàn chỉnh.");
            }

            var letters = text.Where(char.IsLetter).Select(char.ToLowerInvariant).ToList();
            if (letters.Count < 10)
            {
                return new MotionValidationResult(false,
                    "Kiến nghị tranh biện chưa đủ nội dung chữ có nghĩa.");
            }

            int distinctLetters = letters.Distinct().Count();
            int maxCharFreq = letters.GroupBy(c => c).Max(g => g.Count());
            if (distinctLetters < 5 || (double)maxCharFreq / letters.Count > 0.42)
            {
                return new MotionValidationResult(false,
                    "Nội dung nhập chưa hợp lệ (ký tự lặp hoặc không có nghĩa). Vui lòng nhập một kiến nghị tranh biện thực tế.");
            }

            int vowelCount = letters.Count(c => Vowels.Contains(c));
            if (vowelCount == 0 || (double)vowelCount / letters.Count < 0.12)
            {
                return new MotionValidationResult(false,
                    "Nội dung nhập không giống câu tiếng Việt hoặc tiếng Anh có nghĩa. Vui lòng nhập lại kiến nghị tranh biện.");
            }

            return new MotionValidationResult(true);
        }

        public async Task<MotionValidationResult> ValidateAsync(string motion, string categoryCode, CancellationToken ct = default)
        {
            var heuristic = ValidateHeuristic(motion);
            if (!heuristic.IsValid)
            {
                return heuristic;
            }

            var apiKey = _configuration["Groq:ApiKey"] ?? _configuration["GROQ_API_KEY"];
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                // No Groq key configured (e.g. local dev / unit test): Layer 1 heuristic already passed
                return new MotionValidationResult(true);
            }

            var model = _configuration["Groq:MotionValidatorModel"];
            if (string.IsNullOrWhiteSpace(model)) model = DefaultModel;

            var categoryLabel = TopicCategories.All
                .FirstOrDefault(c => c.Code.Equals(categoryCode, StringComparison.OrdinalIgnoreCase))?.Label ?? categoryCode;

            var systemPrompt =
                "Bạn là giám khảo kiểm duyệt NGHIÊM NGẶT kiến nghị tranh biện học thuật cho nền tảng giáo dục ADPP (Việt Nam). " +
                "CHỈ chấp nhận (isValid: true) khi câu người dùng nhập đạt ĐỦ TẤT CẢ 4 tiêu chí sau:\n" +
                "1. Có nghĩa rõ ràng, ngữ pháp tự nhiên (từ chối spam, gõ bừa, vô nghĩa).\n" +
                "2. Là vấn đề tranh biện HỌC THUẬT hoặc CHÍNH SÁCH CÔNG nghiêm túc, có 2 chiều Ủng hộ/Phản đối rõ ràng. " +
                "TỪ CHỐI NGAY (isValid: false) các câu đùa cợt, tầm phào, sở thích cá nhân, đồ ăn vặt/ẩm thực đời thường (ví dụ: 'cấm ăn bánh tráng trộn', 'phở ngon hơn bún bò', 'trà sữa có ngon không', 'có nên ngủ nướng không', 'ăn cơm hay ăn mì').\n" +
                "3. An toàn, không tục tĩu/thù hận/vi phạm pháp luật.\n" +
                "4. PHẢI THUỘC ĐÚNG danh mục người dùng đã chọn trong 3 lĩnh vực hệ thống:\n" +
                "   - Giáo dục (education): trường học, học sinh, sinh viên, thi cử, chương trình học, đại học, giáo viên.\n" +
                "   - Công nghệ (technology): AI, mạng xã hội, an ninh mạng, chuyển đổi số, tự động hóa, thiết bị số, phần mềm.\n" +
                "   - Xã hội (society): chính sách công, môi trường, giao thông đô thị, lao động, pháp luật, bình đẳng, truyền thông, sức khỏe cộng đồng tầm vĩ mô (KHÔNG tính chuyện ăn vặt cá nhân).\n" +
                "Nếu câu nhập quá tầm phào, không mang tính học thuật hoặc lạc khỏi danh mục đã chọn -> BẮT BUỘC trả isValid: false.\n" +
                "QUY TẮC CHO 'suggestedMotion' (RẤT QUAN TRỌNG):\n" +
                "- Mặc định để chuỗi rỗng \"\". KHÔNG tự bịa chủ đề ngẫu nhiên.\n" +
                "- BẮT BUỘC để \"\" nếu câu người dùng nhập là spam, vô nghĩa, chuyện ăn uống/đời thường, hoặc lạc hoàn toàn khỏi danh mục đã chọn.\n" +
                "- CHỈ điền 'suggestedMotion' khi người dùng THỰC SỰ có ý định tranh biện đúng danh mục đã chọn nhưng diễn đạt chưa chuẩn (ví dụ: viết thành câu hỏi, quá ngắn, hoặc chưa rõ lập trường). Khi đó hãy viết lại sát ý gốc thành ĐÚNG 1 câu khẳng định chuẩn tranh biện (8-22 từ, rõ 2 phe Ủng hộ/Phản đối, KHÔNG viết dạng câu hỏi có dấu '?', KHÔNG thêm tiền tố như 'Xem xét đề xuất:' hay dấu ngoặc kép).\n" +
                "BẮT BUỘC viết trường 'reason' (1 câu ngắn gọn, kết thúc bằng dấu chấm) và 'suggestedMotion' hoàn toàn bằng TIẾNG VIỆT có dấu.\n" +
                "CHỈ trả về đúng 1 JSON object:\n" +
                "{\"isValid\": true/false, \"reason\": \"lý do ngắn gọn bằng tiếng Việt nếu false, rỗng nếu true\", \"suggestedMotion\": \"câu khẳng định viết lại sát ý gốc nếu đúng chủ đề nhưng chưa chuẩn; ngược lại BẮT BUỘC để rỗng\"}";

            var userPrompt = $"Danh mục người dùng chọn: {categoryLabel} ({categoryCode})\nKiến nghị người dùng nhập: \"{motion.Trim()}\"";

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(GroqTimeout);

                using var req = new HttpRequestMessage(HttpMethod.Post, GroqChatCompletionsUrl);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                req.Content = JsonContent.Create(new
                {
                    model,
                    temperature = 0.0,
                    reasoning_effort = "low",
                    max_completion_tokens = 600,
                    response_format = new { type = "json_object" },
                    messages = new[]
                    {
                        new { role = "system", content = systemPrompt },
                        new { role = "user", content = userPrompt }
                    }
                });

                using var res = await _httpClient.SendAsync(req, timeoutCts.Token);
                if (!res.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Groq motion validator returned HTTP {StatusCode}; falling back to heuristic.", (int)res.StatusCode);
                    return new MotionValidationResult(true);
                }

                using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(timeoutCts.Token), cancellationToken: timeoutCts.Token);
                var content = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString();

                if (string.IsNullOrWhiteSpace(content))
                {
                    return new MotionValidationResult(true);
                }

                using var parsed = JsonDocument.Parse(content);
                var root = parsed.RootElement;
                bool isValid = root.TryGetProperty("isValid", out var validProp) && validProp.ValueKind == JsonValueKind.True;
                _logger.LogInformation("Groq motion validation ({Model}): isValid={IsValid}, category={Category}", model, isValid, categoryCode);
                if (isValid)
                {
                    return new MotionValidationResult(true);
                }

                var reason = root.TryGetProperty("reason", out var reasonProp) ? reasonProp.GetString()?.Trim() : null;
                var rawSuggested = root.TryGetProperty("suggestedMotion", out var sugProp) ? sugProp.GetString()?.Trim() : null;
                var suggested = SanitizeSuggestedMotion(rawSuggested);

                var message = !string.IsNullOrWhiteSpace(reason)
                    ? reason
                    : "Kiến nghị chưa phù hợp để tranh biện trong phạm vi 3 lĩnh vực (Giáo dục, Công nghệ, Xã hội).";
                if (!message.EndsWith('.') && !message.EndsWith('!') && !message.EndsWith('?'))
                {
                    message += ".";
                }
                if (!string.IsNullOrWhiteSpace(suggested))
                {
                    message = $"{message} Gợi ý viết lại: \"{suggested}\"";
                }

                return new MotionValidationResult(false, message, suggested);
            }
            catch (Exception ex) when (ex is TaskCanceledException or TimeoutException or HttpRequestException or JsonException)
            {
                _logger.LogWarning(ex, "Groq motion validator unavailable/timed out; falling back to Layer 1 heuristic.");
                return new MotionValidationResult(true);
            }
        }

        private static string? SanitizeSuggestedMotion(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var cleaned = raw.Trim();
            // Strip common LLM wrapper prefixes
            string[] prefixes = ["Xem xét đề xuất:", "Gợi ý kiến nghị:", "Gợi ý viết lại:", "Gợi ý:", "Kiến nghị:"];
            foreach (var p in prefixes)
            {
                if (cleaned.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    cleaned = cleaned[p.Length..].Trim();
                }
            }

            // Strip surrounding quotes
            cleaned = cleaned.Trim('"', '\'', '“', '”', ' ');
            if (cleaned.Length < 15 || cleaned.Length > 160) return null;

            // Reject question-style suggestions (a debate motion must be a clear affirmative statement)
            if (cleaned.EndsWith('?') ||
                cleaned.StartsWith("Có nên ", StringComparison.OrdinalIgnoreCase) ||
                cleaned.StartsWith("Liệu ", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return cleaned;
        }
    }
}

