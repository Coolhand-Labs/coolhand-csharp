using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoolhandLabs.Tests.Support;

/// <summary>JSON equality that ignores key order and number spelling (<c>1850.0</c> equals <c>1850</c>).</summary>
public static class JsonAssert
{
    public static void Equivalent(JsonNode? expected, JsonNode? actual) => Compare(Reparse(expected), Reparse(actual), "$");

    /// <summary><see cref="Equivalent"/>, reading a property whose value is null the same as one that is absent.</summary>
    public static void EquivalentIgnoringNulls(JsonNode? expected, JsonNode? actual) =>
        Compare(DropNulls(Reparse(expected)), DropNulls(Reparse(actual)), "$");

    private static JsonNode? DropNulls(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Where(p => p.Value is null).Select(p => p.Key).ToList()) obj.Remove(key);
                foreach (var (_, value) in obj) DropNulls(value);
                break;
            case JsonArray arr:
                foreach (var item in arr) DropNulls(item);
                break;
        }
        return node;
    }

    // Serializer-built nodes hold CLR values (a double is not readable as decimal); parsed ones hold JSON text.
    private static JsonNode? Reparse(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    private static void Compare(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected)
        {
            case null:
                Assert.True(actual is null, path + ": expected null, got " + actual?.ToJsonString());
                break;
            case JsonObject e:
                var a = Assert.IsType<JsonObject>(actual);
                Assert.Equal(e.Select(p => p.Key).Order(), a.Select(p => p.Key).Order());
                foreach (var (key, value) in e) Compare(value, a[key], path + "." + key);
                break;
            case JsonArray e:
                var arr = Assert.IsType<JsonArray>(actual);
                Assert.Equal(e.Count, arr.Count);
                for (var i = 0; i < e.Count; i++) Compare(e[i], arr[i], path + "[" + i + "]");
                break;
            default:
                Assert.True(actual is JsonValue, path + ": expected " + expected.ToJsonString() + ", got " + actual?.ToJsonString());
                if (expected.GetValueKind() == JsonValueKind.Number && actual!.GetValueKind() == JsonValueKind.Number)
                {
                    Assert.True(expected.GetValue<decimal>() == actual.GetValue<decimal>(),
                        path + ": expected " + expected.ToJsonString() + ", got " + actual.ToJsonString());
                }
                else
                {
                    Assert.True(expected.ToJsonString() == actual!.ToJsonString(),
                        path + ": expected " + expected.ToJsonString() + ", got " + actual.ToJsonString());
                }
                break;
        }
    }
}
