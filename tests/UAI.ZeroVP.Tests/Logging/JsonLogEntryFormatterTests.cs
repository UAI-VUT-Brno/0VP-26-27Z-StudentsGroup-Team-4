using System.Text.Json;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.API.Logging;

namespace UAI.ZeroVP.Tests.Logging;

public sealed class JsonLogEntryFormatterTests
{
    [Fact]
    public void Format_WritesFloatAsNumberAndDateTimeOffsetAsRoundTripString()
    {
        var timestamp = new DateTimeOffset(2026, 12, 4, 15, 30, 0, TimeSpan.Zero);
        var value = new DateTimeOffset(2026, 12, 4, 10, 30, 0, TimeSpan.FromHours(-5));
        KeyValuePair<string, object?>[] state =
        [
            new("FloatValue", 12.5f),
            new("DateTimeOffsetValue", value)
        ];

        var json = JsonLogEntryFormatter.Format(
            timestamp,
            "Test.Formatter",
            LogLevel.Information,
            default,
            state,
            exception: null,
            "formatted message");

        using var document = JsonDocument.Parse(json);
        var properties = document.RootElement.GetProperty("properties");
        Assert.Equal(JsonValueKind.Number, properties.GetProperty("FloatValue").ValueKind);
        Assert.Equal(12.5, properties.GetProperty("FloatValue").GetDouble());
        Assert.Equal(value.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            properties.GetProperty("DateTimeOffsetValue").GetString());
    }
}
