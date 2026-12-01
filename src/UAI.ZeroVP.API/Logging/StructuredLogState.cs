using System.Collections;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Log entry state carrying a preformatted message and arbitrary named properties.
/// <para>
/// Message templates (<c>"... {Name} ..."</c>) only attach values that appear in the text.
/// Middleware needs to attach extra properties that do not fit into the sentence
/// (TraceId, Route, Result, Error) - this type enables that.
/// </para>
/// </summary>
internal sealed class StructuredLogState : IReadOnlyList<KeyValuePair<string, object?>>
{
    private readonly List<KeyValuePair<string, object?>> _items = [];

    public StructuredLogState(string message)
    {
        Message = message;
    }

    /// <summary>Human-readable entry message.</summary>
    public string Message { get; }

    public int Count => _items.Count;

    public KeyValuePair<string, object?> this[int index] => _items[index];

    /// <summary>Adds a named property and returns the same instance (fluent API).</summary>
    public StructuredLogState With(string name, object? value)
    {
        _items.Add(new KeyValuePair<string, object?>(name, value));
        return this;
    }

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
