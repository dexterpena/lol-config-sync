using System.Text.Json.Nodes;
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
    public static JsonObject Overlay(JsonObject api, string? path)
    {
        if (path is null || !File.Exists(path)) return api;
        foreach (var (section, node) in GameCfgFile.ReadAll(path))
        {
            if (node is not JsonObject values) continue;
            foreach (var (name, value) in values)
            {
                if (!SectionMap.IsSyncableExtra(section, name)) continue;
                if (api[section] is not JsonObject target)
                {
                    target = [];
                    api[section] = target;
                }
                if (!target.ContainsKey(name)) target[name] = value?.DeepClone();
            }
        }
        return api;
    }
}
