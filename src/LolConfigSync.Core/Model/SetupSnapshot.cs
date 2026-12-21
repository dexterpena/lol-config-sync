using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.Core.Model;

public enum SnapshotPart { Game, Input, Video, Runes, ItemSets, Client }

/// <summary>
/// A full set of settings: the user's main setup, or an account backup.
/// Key/value settings are shaped <c>{section: {key: value}}</c>.
/// </summary>
public sealed class SetupSnapshot : IJsonOnDeserialized
{
    public JsonObject GameSettings { get; set; } = [];
    private JsonObject _inputSettings = [];

    /// <summary>Hotkeys. Empty values are stored as <c>[&lt;Unbound&gt;]</c>, which is how League keeps them.</summary>
    public JsonObject InputSettings
    {
        get => _inputSettings;
        set => _inputSettings = InputNormalizer.Normalize(value);
    }
    public JsonObject VideoSettings { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasChampionBindings { get; set; }
    public JsonArray RunePages { get; set; } = [];
    public JsonArray ItemSets { get; set; } = [];

    /// <summary><c>{category: {data, schemaVersion}}</c> for allowlisted client preference categories.</summary>
    public JsonObject ClientSettings { get; set; } = [];

    void IJsonOnDeserialized.OnDeserialized()
    {
        SectionMap.SeparateGraphics(GameSettings, VideoSettings);
        SectionMap.RemoveExcludedExtras(GameSettings);
        SectionMap.RemoveExcludedExtras(InputSettings);
        ClientPreferences.RemovePartyHistory(ClientSettings["lol-parties-game-select"]?["data"] as JsonObject);
        if (!HasChampionBindings)
        {
            // Earlier releases converted "inherit" to "unbound". Recover ambiguous champion
            // values on the next full read of main instead of applying them to another account.
            foreach (var (section, node) in InputSettings)
                if (InputNormalizer.IsChampionSection(section) && node is JsonObject keys)
                    foreach (var name in keys.Where(k => k.Value?.ToString() == InputNormalizer.Unbound).Select(k => k.Key).ToList())
                        keys.Remove(name);
        }
        // Older snapshots included incidental history alongside settings. Keep only stored
        // preferences here. Missing fields must be learned from main, never from an alt.
        foreach (var (category, group) in ClientPreferences.Groups)
        {
            if (ClientSettings[category] is not JsonObject setting || setting["data"] is not JsonObject old) continue;
            var data = new JsonObject();
            group.CopyStored(old, data);
            setting["data"] = data;
            // Older captures kept version 0 for the same role-to-champion map the gateway reads as v1.
            if (category == "lol-champ-select" && data["favorites"] is JsonObject &&
                setting["schemaVersion"] is JsonValue version && version.TryGetValue<int>(out var v) && v == 0)
                setting["schemaVersion"] = 1;
        }
    }

    // Older backups have no record of which reads failed.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<SnapshotPart>? UnreadableParts { get; set; }

    internal void CopyPartsFrom(SetupSnapshot source, IEnumerable<SnapshotPart> parts)
    {
        foreach (var part in parts)
        {
            switch (part)
            {
                case SnapshotPart.Game: GameSettings = source.GameSettings; break;
                case SnapshotPart.Input:
                    InputSettings = source.InputSettings;
                    HasChampionBindings = source.HasChampionBindings;
                    break;
                case SnapshotPart.Video: VideoSettings = source.VideoSettings; break;
                case SnapshotPart.Runes: RunePages = source.RunePages; break;
                case SnapshotPart.ItemSets: ItemSets = source.ItemSets; break;
                case SnapshotPart.Client: ClientSettings = source.ClientSettings; break;
            }
        }
    }

    public DateTimeOffset CapturedAt { get; set; }
    public string CapturedFromPuuid { get; set; } = "";
    public string CapturedFromRiotId { get; set; } = "";

    public JsonObject Settings(SettingsKind kind) => kind switch
    {
        SettingsKind.Game => GameSettings,
        SettingsKind.Input => InputSettings,
        SettingsKind.Video => VideoSettings,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public SetupSnapshot DeepClone() =>
        JsonSerializer.Deserialize<SetupSnapshot>(JsonSerializer.Serialize(this))!;
}
