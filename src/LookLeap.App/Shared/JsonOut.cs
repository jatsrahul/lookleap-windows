using System.Collections;
using System.Text;
using System.Text.Json;

namespace LookLeap.App;

/// <summary>
/// Writes a report (the self-test's, the end-to-end run's) as JSON. A report
/// is built from dictionaries, lists, texts, numbers and yes/no values; keys
/// are written in alphabetical order so that two reports can be compared line
/// by line. Written by hand, so nothing depends on reflection.
/// </summary>
internal static class JsonOut
{
    public static string Write(IReadOnlyDictionary<string, object?> report)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            // Keep "·", "…" and accented letters readable in the file.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            WriteValue(writer, report);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A number for a report: three decimals, and null for anything JSON cannot hold (infinity, not-a-number).</summary>
    public static object? Rounded(double value) => double.IsFinite(value) ? Math.Round(value * 1000) / 1000 : null;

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
            case int whole:
                writer.WriteNumberValue(whole);
                break;
            case long whole:
                writer.WriteNumberValue(whole);
                break;
            case double number:
                if (double.IsFinite(number)) writer.WriteNumberValue(number);
                else writer.WriteNullValue();
                break;
            case float number:
                if (float.IsFinite(number)) writer.WriteNumberValue(number);
                else writer.WriteNullValue();
                break;
            case IReadOnlyDictionary<string, object?> map:
                writer.WriteStartObject();
                foreach (var key in map.Keys.Order(StringComparer.Ordinal))
                {
                    writer.WritePropertyName(key);
                    WriteValue(writer, map[key]);
                }
                writer.WriteEndObject();
                break;
            case IEnumerable list:
                writer.WriteStartArray();
                foreach (var item in list) WriteValue(writer, item);
                writer.WriteEndArray();
                break;
            default:
                writer.WriteStringValue(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
        }
    }
}
