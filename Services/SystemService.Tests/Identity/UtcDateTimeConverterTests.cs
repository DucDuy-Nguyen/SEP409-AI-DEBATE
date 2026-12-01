using System.Text.Json;
using SystemService.Json;

namespace SystemService.Tests.Identity
{
    /// <summary>API dates go out as UTC with "Z", so the browser does not read a deadline as local time.</summary>
    public class UtcDateTimeConverterTests
    {
        private static readonly JsonSerializerOptions Options = new() { Converters = { new UtcDateTimeConverter() } };

        private sealed record Payload(DateTime At, DateTime? Deadline, DateTime? None);

        [Fact]
        public void DatabaseDates_AreWrittenAsUtc_NullableToo()
        {
            var fromDb = new DateTime(2026, 11, 29, 11, 50, 0, DateTimeKind.Unspecified);
            var json = JsonSerializer.Serialize(new Payload(DateTime.SpecifyKind(fromDb, DateTimeKind.Utc), fromDb, null), Options);
            Assert.Equal("{\"At\":\"2026-11-29T11:50:00Z\",\"Deadline\":\"2026-11-29T11:50:00Z\",\"None\":null}", json);
        }

        [Fact]
        public void Reading_IsUnchanged()
        {
            var back = JsonSerializer.Deserialize<Payload>("{\"At\":\"2026-11-29T11:50:00Z\",\"Deadline\":\"2026-11-29T11:50:00\",\"None\":null}", Options)!;
            Assert.Equal((DateTimeKind.Utc, 11), (back.At.Kind, back.At.Hour));
            Assert.Equal((DateTimeKind.Unspecified, 11), (back.Deadline!.Value.Kind, back.Deadline.Value.Hour));
        }
    }
}
