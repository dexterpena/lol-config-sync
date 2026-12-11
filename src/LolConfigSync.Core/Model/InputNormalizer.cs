using System.Text.Json;
using System.Text.Json.Nodes;

namespace LolConfigSync.Core.Model;

/// <summary>League stores an unbound hotkey as <c>[&lt;Unbound&gt;]</c> but can report it as empty; both mean the same.</summary>
public static class InputNormalizer
{
    public const string Unbound = "[<Unbound>]";

    /// <summary>Rewrites empty hotkey values in <paramref name="input"/> (<c>{section: {key: value}}</c>) to <see cref="Unbound"/>.</summary>
    public static JsonObject Normalize(JsonObject input)
    {
        foreach (var (_, node) in input)
        {
            if (node is not JsonObject section) continue;
            foreach (var name in section.Where(p => IsEmpty(p.Value)).Select(p => p.Key).ToList()) section[name] = Unbound;
        }
        return input;
    }

    private static bool IsEmpty(JsonNode? value) =>
        value is null || (value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Length == 0);
}
