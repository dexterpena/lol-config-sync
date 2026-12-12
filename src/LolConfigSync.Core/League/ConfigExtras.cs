using System.Text.Json.Nodes;
using System.Text.Json;
using LolConfigSync.Core.Files;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.Core.League;

/// <summary>
/// The client's settings API only lists some of the keys League keeps in game.cfg and input.ini (color filters and many
/// others are missing). This adds the file's other keys, as strings, to what the API returned. Writing them back works
/// through the same API, so only reading needs the files.
/// </summary>
internal static class ConfigExtras
{
    /// <summary>Adds the file's syncable keys that <paramref name="api"/> doesn't have. A missing file adds nothing.</summary>
    public static JsonObject Overlay(JsonObject api, string? path, out bool readProfile)
    {
        readProfile = false;
        if (path is null) return api;
        if (File.Exists(path))
        {
            var ini = GameCfgFile.ReadAll(path);
            readProfile = ini.Count > 0;
            foreach (var (section, node) in ini)
            {
                if (node is JsonObject values)
                    foreach (var (name, value) in values) AddMissing(api, section, name, value);
            }
        }
        // The game persists some bindings and HUD values only in this companion file.
        var persisted = Path.Combine(Path.GetDirectoryName(path)!, "PersistedSettings.json");
        if (!File.Exists(persisted)) return api;
        using var stream = new FileStream(persisted, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (JsonNode.Parse(stream)?["files"] is not JsonArray files)
            throw new JsonException("Expected League's persisted settings file list.");
        foreach (var file in files.OfType<JsonObject>())
        {
            if (!string.Equals((string?)file["name"], Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)
                || file["sections"] is not JsonArray sections) continue;
            readProfile = true;
            foreach (var group in sections.OfType<JsonObject>())
            {
                if (group["name"] is not JsonValue section || group["settings"] is not JsonArray settings) continue;
                foreach (var setting in settings.OfType<JsonObject>())
                {
                    if (setting["name"] is JsonValue name && setting["value"] is JsonValue value)
                        AddMissing(api, section.GetValue<string>(), name.GetValue<string>(), value);
                }
            }
        }
        return api;
    }

    private static void AddMissing(JsonObject api, string section, string name, JsonNode? value)
    {
        if (!SectionMap.IsSyncableExtra(section, name)) return;
        if (api[section] is not JsonObject target) api[section] = target = [];
        if (!target.ContainsKey(name)) target[name] = value?.DeepClone();
    }
}
