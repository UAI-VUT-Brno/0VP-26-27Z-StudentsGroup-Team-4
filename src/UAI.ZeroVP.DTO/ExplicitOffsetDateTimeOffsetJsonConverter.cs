using System.Text.Json;
using System.Text.Json.Serialization;

namespace UAI.ZeroVP.DTO;

/// <summary>
/// Reads nullable date-time values only when the JSON timestamp contains an explicit UTC offset.
/// </summary>
public sealed class ExplicitOffsetDateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset?>
{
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
        if (value is null || !HasExplicitOffset(value) || !reader.TryGetDateTimeOffset(out var timestamp))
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
