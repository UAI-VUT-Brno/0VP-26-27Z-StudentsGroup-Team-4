using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Tests;

/// <summary>Direct unit tests for <see cref="ExplicitOffsetDateTimeOffsetJsonConverter"/>.</summary>
public sealed class ExplicitOffsetDateTimeOffsetJsonConverterTests
{
    private static readonly JsonSerializerOptions DirectOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new ExplicitOffsetDateTimeOffsetJsonConverter() }
    };

    private static readonly JsonSerializerOptions PropertyOptions = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("\"2026-11-02T09:00:00Z\"", 9, 0)]
    [InlineData("\"2026-11-02T09:00:00z\"", 9, 0)]
    [InlineData("\"2026-11-02T09:00Z\"", 9, 0)]
    [InlineData("\"2026-11-02T09:00z\"", 9, 0)]
    [InlineData("\"2026-11-02T10:00+01:00\"", 10, 1)]
    [InlineData("\"2026-11-02T10:00:00+01:00\"", 10, 1)]
    [InlineData("\"2026-11-02T04:00:00-05:00\"", 4, -5)]
    public void Read_ValidExplicitOffset_PreservesOffsetAndInstant(string json, int expectedHour, int expectedOffsetHours)
    {
        var parsed = JsonSerializer.Deserialize<DateTimeOffset?>(json, DirectOptions);

        Assert.NotNull(parsed);
        Assert.Equal(expectedHour, parsed.Value.Hour);
        Assert.Equal(TimeSpan.FromHours(expectedOffsetHours), parsed.Value.Offset);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero), parsed.Value.ToUniversalTime());
    }

    [Theory]
    [InlineData("\"2026-11-02T09:00:00.1234567Z\"")]
    [InlineData("\"2026-11-02T09:00:00.1234567z\"")]
    public void Read_ValidFractionalSecondsWithUtcDesignator_Succeeds(string json)
    {
        var parsed = JsonSerializer.Deserialize<DateTimeOffset?>(json, DirectOptions);

        Assert.NotNull(parsed);
        Assert.Equal(TimeSpan.Zero, parsed.Value.Offset);
        Assert.Equal(123, parsed.Value.Millisecond);
    }

    [Fact]
    public void Read_JsonNull_ReturnsNull()
    {
        var direct = JsonSerializer.Deserialize<DateTimeOffset?>("null", DirectOptions);
        var wrapped = JsonSerializer.Deserialize<Payload>("""{"value":null}""", PropertyOptions);

        Assert.Null(direct);
        Assert.NotNull(wrapped);
        Assert.Null(wrapped.Value);
    }

    [Theory]
    [InlineData("\"2026-11-02T09:00:00\"")]
    [InlineData("\"2026-11-02T09:00:00+0100\"")]
    [InlineData("\"2026-11-02T09:00:00+01\"")]
    [InlineData("\"2026-11-02\"")]
    [InlineData("\"2026-11-02z\"")]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    [InlineData("\"not-a-dateZ\"")]
    [InlineData("\"not-a-datez\"")]
    public void Read_InvalidOrOffsetlessTimestampString_ThrowsJsonException(string json)
    {
        var exception = Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<DateTimeOffset?>(json, DirectOptions));

        Assert.Contains("explicit UTC offset", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void Read_NonStringJsonToken_ThrowsJsonException(string json)
    {
        var exception = Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<DateTimeOffset?>(json, DirectOptions));

        Assert.Contains("string with an explicit UTC offset", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Write_NonZeroOffset_SerializesUtcValue()
    {
        var value = new DateTimeOffset(2026, 11, 2, 11, 0, 0, TimeSpan.FromHours(2));

        var json = JsonSerializer.Serialize<DateTimeOffset?>(value, DirectOptions);

        using var doc = JsonDocument.Parse(json);
        var raw = doc.RootElement.GetString();
        Assert.NotNull(raw);
        var roundTripped = DateTimeOffset.Parse(raw, CultureInfo.InvariantCulture);
        Assert.Equal(TimeSpan.Zero, roundTripped.Offset);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero), roundTripped);
    }

    [Fact]
    public void Write_NullValue_SerializesJsonNull()
    {
        var json = JsonSerializer.Serialize<DateTimeOffset?>(null, DirectOptions);

        Assert.Equal("null", json);
    }

    private sealed record Payload
    {
        [JsonConverter(typeof(ExplicitOffsetDateTimeOffsetJsonConverter))]
        public DateTimeOffset? Value { get; init; }
    }
}
