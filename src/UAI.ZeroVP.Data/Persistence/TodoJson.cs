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
        Converters = { new JsonStringEnumConverter() }
    };
}
