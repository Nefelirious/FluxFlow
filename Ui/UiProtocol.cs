using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluxFlow;

/// <summary>The JSON between the page and C#: parse what the page sends, build what C# sends.</summary>
static class UiProtocol
{
    const int MaxName = 64;
    static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement.Clone();

    public static JsonSerializerOptions Json { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static bool TryParse(string json, out UiIn msg)
    {
        msg = null!;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("t", out var t) || t.ValueKind != JsonValueKind.String) return false;
            string type = t.GetString()!;
            if (type == "ready") { msg = new UiIn(type, "", default); return true; }
            if (type != "set" && type != "do") return false;
            if (!root.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) return false;
            string name = n.GetString()!;
            if (name.Length > MaxName) return false;
            JsonElement value;
            if (type == "set")
            {
                if (!root.TryGetProperty("value", out var v)) return false;
                value = v.Clone();
            }
            else
            {
                if (root.TryGetProperty("args", out var a))
                {
                    if (a.ValueKind != JsonValueKind.Object) return false;
                    value = a.Clone();
                }
                else value = EmptyObject;
            }
            msg = new UiIn(type, name, value);
            return true;
        }
        catch (JsonException) { return false; }
    }

    public static string Init(string version, string label, object schema, IEnumerable<string> actions, IEnumerable<string> tools) =>
        JsonSerializer.Serialize(new { t = "init", version, label, schema, actions, tools }, Json);

    public static string State(UiState state) => JsonSerializer.Serialize(new { t = "state", state }, Json);

    public static string Toast(string text) => JsonSerializer.Serialize(new { t = "toast", text }, Json);

    public static string Dialog(UiDialog d) => JsonSerializer.Serialize(new { t = "dialog", dialog = d }, Json);
}
