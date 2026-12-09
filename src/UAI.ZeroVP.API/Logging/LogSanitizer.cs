using System.Globalization;
using System.Text;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Sanitizes user-supplied text (such as task titles) before inserting it into a log message.
/// <para>
/// Plain-text console logs print messages verbatim. A newline character inside a value would
/// forge a new log line (CWE-117, log forging). Control characters are therefore replaced with
/// visible escape sequences: <c>\r</c>, <c>\n</c>, <c>\t</c>, and others as <c>\u</c> followed by four
/// lowercase hexadecimal digits (for example <c>\u001b</c>).
/// The JSON file logger escapes values itself; this helper protects plain-text outputs.
/// </para>
/// <para>
/// Only the logged copy is modified - stored data (the task in the repository and API responses)
/// remains unchanged.
/// </para>
/// </summary>
public static class LogSanitizer
{
    /// <summary>
    /// Returns the value without characters that would break lines or obfuscate text in plain-text logs.
    /// Values without such characters are returned unchanged (same string instance).
    /// </summary>
    public static string? ForLog(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        StringBuilder? builder = null;
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (builder is null && !NeedsEscaping(character))
            {
                continue;
            }

            if (builder is null)
            {
                builder = new StringBuilder(value.Length + 16);
                builder.Append(value, 0, index);
            }

            switch (character)
            {
                case '\r':
                    builder.Append(@"\r");
                    break;
                case '\n':
                    builder.Append(@"\n");
                    break;
                case '\t':
                    builder.Append(@"\t");
                    break;
                default:
                    if (NeedsEscaping(character))
                    {
                        builder.Append(@"\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        return builder?.ToString() ?? value;
    }

    // Control characters (including U+0085 NEL), Unicode line/paragraph separators that some
    // log viewers also treat as line breaks, and invisible format characters such as U+202E
    // (right-to-left override) that can make a log line read differently than it is.
    private static bool NeedsEscaping(char character) =>
        char.IsControl(character)
        || character is '\x2028' or '\x2029'
        || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.Format;
}
