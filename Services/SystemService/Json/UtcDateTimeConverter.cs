using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SystemService.Json
{
    /// <summary>
    /// Every DateTime the API stores is UTC, but SQL Server datetime2 comes back with Kind Unspecified and would be
    /// written without a time zone ("2026-11-29T11:50:00"). A browser reads that as local time (7 hours off in Vietnam),
    /// so a check-in deadline in the future showed as already passed. Written as UTC with "Z" instead.
    /// Reading is unchanged. Also applies to DateTime?.
    /// </summary>
    public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetDateTime();

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        {
            var utc = value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            };
            writer.WriteStringValue(utc);
        }
    }
}
