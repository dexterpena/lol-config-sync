using System.Text.Json.Nodes;
using LolConfigSync.Core.Model;

namespace LolConfigSync.Core.Sync;

/// <summary>Keeps only the settings the user has chosen to sync.</summary>
public static class SettingsFilter
{
    // League can ship overlapping defaults but applying one through the settings API unbinds
    // the other. Never send a TFT or spectator shortcut that would take a gameplay key.
    // Each binding is patched as a whole, including its secondary chord.
    internal static HashSet<SettingKey> SkipConflictingModeShortcuts(JsonObject wanted, JsonObject current)
    {
        var skipped = new HashSet<SettingKey>();
        if (wanted["GameEvents"] is not JsonObject game) return skipped;
        var gameplay = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in new[] { "GameEvents", "HUDEvents", "Quickbinds", "WASD" })
        {
            // Include the account's existing bindings for excluded or unsaved actions.
            foreach (var source in new[] { wanted, current })
            {
                if (source[section] is not JsonObject bindings) continue;
                foreach (var (name, value) in bindings)
                {
                    if (section == "GameEvents" && InputNormalizer.IsModeShortcut(name)) continue;
                    if (source == current && wanted[section] is JsonObject saved && saved.ContainsKey(name)) continue;
                    foreach (var chord in InputNormalizer.HotkeyChords(value)) gameplay.Add(chord.Normalized);
                }
            }
        }
        foreach (var (name, value) in game)
            if (InputNormalizer.IsModeShortcut(name) && InputNormalizer.HotkeyChords(value).Any(c => gameplay.Contains(c.Normalized)))
                skipped.Add(new SettingKey(SettingsKind.Input, "GameEvents", name));
        foreach (var key in skipped) game.Remove(key.Name);
        if (game.Count == 0) wanted.Remove("GameEvents");
        return skipped;
    }

    /// <summary>Returns a deep copy without disabled sections, excluded keys, or sections left empty.</summary>
    public static JsonObject Apply(JsonObject settings, SettingsKind kind, AppSettings app)
    {
        var result = new JsonObject();
        foreach (var (section, node) in settings)
        {
            if (node is not JsonObject values) continue;
            if (!app.IsEnabled(SectionMap.SectionFor(kind, section))) continue;

            var kept = new JsonObject();
            foreach (var (name, value) in values)
            {
                if (app.IsExcluded(new SettingKey(kind, section, name))) continue;
                kept[name] = value?.DeepClone();
            }
            if (kept.Count > 0) result[section] = kept;
        }
        return result;
    }
}
