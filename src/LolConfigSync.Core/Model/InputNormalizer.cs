using System.Text.Json;
using System.Text.Json.Nodes;

namespace LolConfigSync.Core.Model;

/// <summary>Global empty bindings mean unbound. Empty champion bindings inherit their global binding.</summary>
public static class InputNormalizer
{
    public const string Unbound = "[<Unbound>]";

    /// <summary>Rewrites empty hotkey values in <paramref name="input"/> (<c>{section: {key: value}}</c>) to <see cref="Unbound"/>.</summary>
    public static JsonObject Normalize(JsonObject input)
    {
        foreach (var (nameOfSection, node) in input)
        {
            if (node is not JsonObject section) continue;
            foreach (var name in section.Where(p => IsEmpty(p.Value)).Select(p => p.Key).ToList())
                section[name] = IsChampionSection(nameOfSection) ? "" : Unbound;
        }
        return input;
    }

    internal static bool IsChampionSection(string section)
    {
        var dot = section.IndexOf('.');
        return dot > 0 && dot < section.Length - 1 &&
            section[..dot] is "Quickbinds" or "GameEvents" or "WASD" or "HUDEvents" or "ShopEvents";
    }

    // An untouched champion may have no row at all. Clearing an override in Practice Tool
    // writes an empty string. Expand only keys known to the other account for this comparison.
    internal static void AddInherited(JsonObject input, JsonObject other)
    {
        foreach (var (section, node) in other)
        {
            if (!IsChampionSection(section) || node is not JsonObject keys) continue;
            if (input[section] is not JsonObject values) input[section] = values = [];
            foreach (var (name, _) in keys)
                if (!values.ContainsKey(name)) values[name] = "";
        }
    }

    private static bool IsEmpty(JsonNode? value) =>
        value is null || (value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Length == 0);
}
