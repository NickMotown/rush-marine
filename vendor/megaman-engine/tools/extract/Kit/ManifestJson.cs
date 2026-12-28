using System.Collections;
using System.Globalization;
using System.Text;

namespace Extract;

/// <summary>A JSON object's members in the order they are written (Python's dict order, which the manifests
/// keep).</summary>
public sealed class JsonFields : List<(string Key, object? Value)>;

/// <summary>
/// A manifest's JSON exactly as the Python extractors wrote it with <c>json.dump(value, f, indent=n)</c>, so
/// the C# pack can be compared to the Python one byte for byte, and the packs the players already have keep their
/// form: <paramref name="indent"/> spaces a level (1 for the DOS games, 2 for the Game Boy games), each list item and member on its own line, <c>", "</c> never at a line's end, <c>": "</c>
/// between key and value, <c>[]</c> and <c>{}</c> when empty, no line end after the last brace. Strings escape
/// <c>"</c>, <c>\</c>, the control characters (<c>\n \r \t \b \f</c> by name, the rest <c>\u00xx</c>) and, with
/// <paramref name="ensureAscii"/> (Python's default), every character outside space to <c>~</c> as lower-case
/// <c>\uxxxx</c>, a pair for one past U+FFFF. Values: strings, whole numbers, floats (<see cref="Number"/>), booleans, null, lists and
/// <see cref="JsonFields"/>. With <c>ensureAscii: false</c> and <c>indent: 1</c> it is also Node's
/// <c>JSON.stringify(value, null, 1)</c> for these values (the NES packs' files, mme-classic-nes's tools/extract): the
/// same separators and escapes, other characters as they are.
/// </summary>
public static class ManifestJson
{
    /// <summary>The indent that writes no line ends and no spaces (<see cref="WriteCompact"/>).</summary>
    const int Compact = -1;

    /// <summary>The same values as Python's <c>json.dumps(value, separators=(",", ":"))</c> writes them (mme-x-snes's
    /// stage files): no line end, no space, <c>","</c> between items and <c>":"</c> between key and
    /// value, the strings as <see cref="Write"/> escapes them.</summary>
    public static string WriteCompact(object? value, bool ensureAscii = true)
    {
        var sb = new StringBuilder();
        Value(sb, value, ensureAscii, 0, Compact);
        return sb.ToString();
    }

    public static string Write(object? value, bool ensureAscii = true, int indent = 1)
    {
        var sb = new StringBuilder();
        Value(sb, value, ensureAscii, 0, indent);
        return sb.ToString();
    }

    static void Value(StringBuilder sb, object? value, bool ascii, int depth, int indent)
    {
        switch (value)
        {
            case null:
                sb.Append("null");
                break;
            case bool b:
                sb.Append(b ? "true" : "false");
                break;
            case string s:
                Text(sb, s, ascii);
                break;
            case int or long or uint or ushort or short or byte or sbyte:
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
            case double d:
                sb.Append(Number(d));
                break;
            case JsonFields fields:
                sb.Append('{');
                for (int i = 0; i < fields.Count; i++)
                {
                    Separate(sb, i, depth, indent);
                    Text(sb, fields[i].Key, ascii);
                    sb.Append(indent == Compact ? ":" : ": ");
                    Value(sb, fields[i].Value, ascii, depth + 1, indent);
                }
                Close(sb, '}', fields.Count, depth, indent);
                break;
            case IEnumerable items:
                var list = items.Cast<object?>().ToList();
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    Separate(sb, i, depth, indent);
                    Value(sb, list[i], ascii, depth + 1, indent);
                }
                Close(sb, ']', list.Count, depth, indent);
                break;
            default:
                throw new ArgumentException($"no manifest JSON form for a {value?.GetType().Name} ({value})");
        }
    }

    /// <summary>Python's <c>repr</c> of a float: the shortest digits that read back as it, <c>.0</c> on a whole one. One
    /// Python would write with an exponent, or one that is no number, is refused.</summary>
    static string Number(double value)
    {
        if (value != 0 && Math.Abs(value) is not (>= 1e-4 and < 1e15)) throw new ArgumentException($"no manifest JSON form for the number {value}");
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') ? text : text + ".0";
    }

    static void Separate(StringBuilder sb, int index, int depth, int indent)
    {
        if (index > 0) sb.Append(',');
        if (indent == Compact) return;
        sb.Append('\n').Append(' ', (depth + 1) * indent);
    }

    static void Close(StringBuilder sb, char bracket, int count, int depth, int indent)
    {
        if (count > 0 && indent != Compact) sb.Append('\n').Append(' ', depth * indent);
        sb.Append(bracket);
    }

    static void Text(StringBuilder sb, string s, bool ascii)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20 || (ascii && c > 0x7E)) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
