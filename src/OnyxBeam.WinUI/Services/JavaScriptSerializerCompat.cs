using System.Text.Encodings.Web;
using System.Text.Json;

// OnyxBeam's original protocol layer uses JavaScriptSerializer. This narrow adapter
// keeps its existing call sites and dictionary/list wire model while targeting modern .NET.
namespace System.Web.Script.Serialization;

internal sealed class JavaScriptSerializer
{
    // Retained for source compatibility; System.Text.Json has no equivalent length cap by default.
    public int MaxJsonLength { get; set; } = int.MaxValue;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    public string Serialize(object value) => JsonSerializer.Serialize(value, WriteOptions);

    public object DeserializeObject(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ConvertElement(document.RootElement);
    }

    private static object ConvertElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var dictionary = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                    dictionary[property.Name] = ConvertElement(property.Value);
                return dictionary;
            case JsonValueKind.Array:
                var list = new List<object>();
                foreach (var item in element.EnumerateArray()) list.Add(ConvertElement(item));
                return list;
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Number:
                if (element.TryGetInt32(out int intValue)) return intValue;
                if (element.TryGetInt64(out long longValue)) return longValue;
                return element.GetDouble();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
            default:
                return null;
        }
    }
}
