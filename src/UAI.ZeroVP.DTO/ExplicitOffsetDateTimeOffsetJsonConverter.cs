using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UAI.ZeroVP.DTO;

/// <summary>
/// Reads nullable date-time values only when the JSON timestamp contains an explicit offset
/// (<c>Z</c> or <c>±HH:MM</c>); the value itself may be in any time zone.
/// </summary>
/// <remarks>
/// Intended specifically for <see cref="Nullable{DateTimeOffset}"/> DTO properties: <see cref="HandleNull"/>
/// returns <c>true</c> so JSON <c>null</c> deserializes to <c>null</c> and lets <c>[Required]</c> or full-update
/// clearing rules handle it. It validates ISO 8601-1 extended offsets (<c>Z</c>/<c>z</c> or <c>±HH:MM</c>),
/// unlike query-string binding in <c>AsOfUtcModelBinder</c> which also normalizes <c>±HHMM</c> and excess
/// fractional digits. When ASP.NET Core MVC model binding catches <see cref="JsonException"/>, the client
/// receives a 400 validation response under the JSON property path rather than the raw exception message.
/// </remarks>
public sealed class ExplicitOffsetDateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset?>
{
    private static readonly string[] LowercaseUtcFormats =
    [
        "yyyy-MM-dd'T'HH:mm'z'",
        "yyyy-MM-dd'T'HH:mm:ss'z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'z'"
    ];

    /// <summary>Handles JSON null values so optional date-time properties remain nullable.</summary>
    public override bool HandleNull => true;

    /// <summary>Reads a timestamp with an explicit UTC offset, or a JSON null.</summary>
    /// <exception cref="JsonException">The token is not null or a timestamp with an explicit offset.</exception>
    public override DateTimeOffset? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("The timestamp must be a string with an explicit UTC offset.");
        }

        var value = reader.GetString();
        if (value is null || !HasExplicitOffset(value) || !TryReadDateTimeOffset(ref reader, value, out var timestamp))
        {
            throw new JsonException("The timestamp must be a valid ISO 8601 date and time with an explicit UTC offset.");
        }

        return timestamp;
    }

    /// <summary>Writes a nullable timestamp in UTC.</summary>
    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStringValue(value.Value.ToUniversalTime());
    }

    private static bool TryReadDateTimeOffset(ref Utf8JsonReader reader, string value, out DateTimeOffset timestamp)
    {
        if (reader.TryGetDateTimeOffset(out timestamp))
        {
            return true;
        }

        // Utf8JsonReader.TryGetDateTimeOffset requires uppercase 'Z', whereas HasExplicitOffset and RFC 3339 accept 'z'.
        return value.EndsWith('z') && DateTimeOffset.TryParseExact(
            value,
            LowercaseUtcFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out timestamp);
    }

    private static bool HasExplicitOffset(string value)
    {
        if (value.EndsWith('Z') || value.EndsWith('z'))
        {
            return true;
        }

        var offsetStart = value.Length - 6;
        return offsetStart > 0
            && value[offsetStart] is '+' or '-'
            && value[offsetStart + 3] == ':'
            && char.IsAsciiDigit(value[offsetStart + 1])
            && char.IsAsciiDigit(value[offsetStart + 2])
            && char.IsAsciiDigit(value[offsetStart + 4])
            && char.IsAsciiDigit(value[offsetStart + 5]);
    }
}
