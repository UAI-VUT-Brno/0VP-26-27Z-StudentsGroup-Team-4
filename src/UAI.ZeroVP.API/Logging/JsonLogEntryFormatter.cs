using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Formats a single log entry as one JSON line (JSON Lines format).
/// Fixed fields are at the top level; remaining message values are placed in <c>properties</c>.
/// </summary>
internal static class JsonLogEntryFormatter
{
    private const string ResultSuccess = "Success";
    private const string ResultFailure = "Failure";

    // UnsafeRelaxed keeps non-ASCII characters readable instead of escaping them as \uXXXX.
    // The output is never embedded in HTML, so this is safe. Control characters (newlines)
    // are still escaped, preventing request values from forging extra log lines.
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Format<TState>(
        DateTimeOffset timestamp,
        string category,
        LogLevel level,
        EventId eventId,
        TState state,
        Exception? exception,
        string message)
    {
        string? result = null;
        string? error = null;
        List<KeyValuePair<string, object?>>? properties = null;

        if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var pair in pairs)
            {
                switch (pair.Key)
                {
                    case "{OriginalFormat}":
                        break; // message template - the formatted message is already written
                    case "Result":
                        result = ToText(pair.Value);
                        break;
                    case "Error":
                        error = ToText(pair.Value);
                        break;
                    default:
                        (properties ??= new List<KeyValuePair<string, object?>>()).Add(pair);
                        break;
                }
            }
        }

        // Derive result when not explicitly provided: exception or Error+ level = Failure.
        result ??= exception is not null || level >= LogLevel.Error ? ResultFailure : ResultSuccess;
        error ??= exception is null ? null : $"{exception.GetType().Name}: {exception.Message}";

        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("timestamp", timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            writer.WriteString("level", level.ToString());
            writer.WriteNumber("eventId", eventId.Id);
            writer.WriteString("event", eventId.Name);   // null is written as JSON null
            writer.WriteString("result", result);
            writer.WriteString("message", message);
            writer.WriteString("error", error);          // null is written as JSON null
            writer.WriteString("category", category);

            if (properties is { Count: > 0 })
            {
                writer.WriteStartObject("properties");
                foreach (var (name, value) in properties)
                {
                    writer.WritePropertyName(name);
                    WriteValue(writer, value);
                }

                writer.WriteEndObject();
            }

            if (exception is not null)
            {
                writer.WriteString("exception", exception.ToString());
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    // Convert.ToString(null, provider) returns an empty string instead of null - and an empty
    // error would mask both exception-derived errors and null on successful requests.
    private static string? ToText(object? value) =>
        value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case float number when float.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case double number when double.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            case DateTimeOffset dateTimeOffset:
                writer.WriteStringValue(dateTimeOffset.ToString("O", CultureInfo.InvariantCulture));
                break;
            default:
                // Guid, DateTime, enums, ... - culture-invariant string representation.
                writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
        }
    }
}
