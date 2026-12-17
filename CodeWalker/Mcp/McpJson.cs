using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodeWalker.Mcp
{
    //Stand-in for System.Web.Script.Serialization.JavaScriptSerializer (not available on .NET 8), on top of System.Text.Json.
    //Keeps the shapes the MCP code relies on: objects come back as Dictionary<string, object>, arrays as object[],
    //numbers as int, long, decimal or double, and public fields are serialized like properties.
    public static class McpJson
    {
        private static readonly JsonSerializerOptions options = new JsonSerializerOptions
        {
            IncludeFields = true,
            MaxDepth = 64,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        public static string Serialize(object o)
        {
            return JsonSerializer.Serialize(o, o?.GetType() ?? typeof(object), options);
        }

        public static object DeserializeObject(string text)
        {
            using (var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64 }))
            {
                return Convert(doc.RootElement);
            }
        }

        private static object Convert(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    var d = new Dictionary<string, object>();
                    foreach (var p in e.EnumerateObject()) d[p.Name] = Convert(p.Value);
                    return d;
                case JsonValueKind.Array:
                    var list = new List<object>();
                    foreach (var item in e.EnumerateArray()) list.Add(Convert(item));
                    return list.ToArray();
                case JsonValueKind.String:
                    return e.GetString();
                case JsonValueKind.Number:
                    if (e.TryGetInt32(out var i)) return i;
                    if (e.TryGetInt64(out var l)) return l;
                    if (e.TryGetDecimal(out var m)) return m;
                    return e.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }
    }
}
