using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Shared JSON serialization settings for tasks. Used by both snapshot persistence
/// and the shared file repository so both modes read and write the same format.
/// </summary>
internal static class TodoJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,

        // The file is meant to be readable by people: keep diacritics as they are instead of \uXXXX.
        // It is never embedded in HTML, so the relaxed escaping is safe here.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,

        // A null in a non-nullable property (e.g. "Title": null) is a corrupted record, not a valid task.
        RespectNullableAnnotations = true,

        // Priorities are written as names. Numbers are still accepted when reading (hand-written or
        // older files); TodoFileReader rejects a number that is not a defined priority.
        Converters = { new JsonStringEnumConverter() }
    };
}
