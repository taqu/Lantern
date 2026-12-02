using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lantern.Core.Search;

public sealed class SearchContentJsonConverter : JsonConverter<string>
{
    // Meilisearch limits indexed word positions per field. Nested attributes give long
    // documents more fields while keeping one record and the same searchable attribute.
    private const int PartLength = 24_000;
    private const int Overlap = SearchQueryValidator.MaxQueryLength + 12;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString()!;

        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Expected document content as a string or a set of text parts.");

        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        StringBuilder content = new();
        foreach (JsonProperty part in document.RootElement.EnumerateObject().OrderBy(part => part.Name, StringComparer.Ordinal))
        {
            if (part.Name.Length < 2 || part.Name[0] != 'p' ||
                !int.TryParse(part.Name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int start) ||
                start > content.Length || part.Value.ValueKind != JsonValueKind.String)
                throw new JsonException("Invalid document content part.");

            string text = part.Value.GetString()!;
            int overlap = content.Length - start;
            if (overlap > text.Length)
                throw new JsonException("Invalid document content part overlap.");
            content.Append(text.AsSpan(overlap));
        }
        return content.ToString();
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (value.Length <= PartLength)
        {
            writer.WriteStringValue(value);
            return;
        }

        writer.WriteStartObject();
        int start = 0;
        while (true)
        {
            int end = value.Length - start <= PartLength
                ? value.Length
                : FindBoundary(value, start + PartLength);
            string name = "p" + start.ToString("D10", CultureInfo.InvariantCulture);
            writer.WriteString(name, value.AsSpan(start, end - start));
            if (end == value.Length)
                break;

            // Retain enough text across a boundary for a phrase query to match either part.
            start = FindBoundary(value, end - Overlap);
        }
        writer.WriteEndObject();
    }

    private static int FindBoundary(string value, int position)
    {
        for (int i = position; i > position - 128; i--)
        {
            if (char.IsWhiteSpace(value[i - 1]))
                return i;
        }
        return char.IsLowSurrogate(value[position]) ? position - 1 : position;
    }
}
