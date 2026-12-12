using System.Text.Json.Nodes;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;

namespace LolConfigSync.Core.Sync;

/// <summary>Maps raw settings sections to the user-facing <see cref="SyncSection"/> toggles.</summary>
public static class SectionMap
{
    /// <summary>Local-only graphics keys in game.cfg, by section.</summary>
    public static IReadOnlyDictionary<string, string[]> VideoKeys { get; } = new Dictionary<string, string[]>
    {
        ["Performance"] = ["ShadowQuality", "FrameCapType", "EnvironmentQuality", "EffectsQuality", "CharacterQuality", "EnableFXAA"],
        ["General"] = ["WindowMode", "Width", "Height", "WaitForVerticalSync"],
    };

    /// <summary>Prefix that marks a client category as a per-PC (local) preference rather than an account one.</summary>
    public const string LocalPrefix = "local:";

    /// <summary>
    /// Settings in <c>game.cfg</c> / <c>input.ini</c> that are never synced: values tied to this PC or this install, or
    /// UI state that changes constantly. A <c>"*"</c> entry excludes the whole section.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> ExtraKeyExclusions { get; } = new Dictionary<string, string[]>
    {
        ["Mobile"] = ["*"],
        ["General"] = ["CfgVersion", "SystemMouseSpeed"],
        ["Voice"] = ["InputDevice"],
        ["ItemShop"] = ["CurrentTab"],
        ["HUDEvents"] = ["evtOnUIMouse1", "evntHudMoveableSelect"],
    };

    /// <summary>True when a key found only in the config files (not offered by the client's settings API) is worth syncing.</summary>
    public static bool IsSyncableExtra(string section, string name)
    {
        if (VideoKeys.TryGetValue(section, out var video) && video.Contains(name)) return false;
        return !(ExtraKeyExclusions.TryGetValue(section, out var excluded) && (excluded.Contains("*") || excluded.Contains(name)));
    }

    /// <summary>Removes keys from <see cref="ExtraKeyExclusions"/> that older snapshots may have captured.</summary>
    internal static void RemoveExcludedExtras(JsonObject settings)
    {
        foreach (var (section, names) in ExtraKeyExclusions)
        {
            if (settings[section] is not JsonObject values) continue;
            if (names.Contains("*"))
            {
                settings.Remove(section);
                continue;
            }
            foreach (var name in names) values.Remove(name);
            if (values.Count == 0) settings.Remove(section);
        }
    }

    // League returns some local graphics keys through the game API as well as game.cfg.
    // Keep a single owner, including for snapshots made before the graphics toggle existed.
    internal static void SeparateGraphics(JsonObject game, JsonObject? video = null)
    {
        foreach (var (section, names) in VideoKeys)
        {
            if (game[section] is not JsonObject values) continue;
            foreach (var name in names)
            {
                if (!values.TryGetPropertyValue(name, out var value)) continue;
                if (video is not null)
                {
                    if (video[section] is not JsonObject local) video[section] = local = [];
                    if (!local.ContainsKey(name)) local[name] = value?.GetValueKind() switch
                    {
                        System.Text.Json.JsonValueKind.True => "1",
                        System.Text.Json.JsonValueKind.False => "0",
                        _ => value?.ToString(),
                    };
                }
                values.Remove(name);
            }
            if (values.Count == 0) game.Remove(section);
        }
    }

    public const string SocialCategory = "social:roster";

    public static bool IsLocalCategory(string category) => category.StartsWith(LocalPrefix, StringComparison.Ordinal);

    /// <summary>Client preference categories worth syncing (account ones, then per-PC ones); everything else is per-account history or tooltip flags.</summary>
    public static IReadOnlyList<string> ClientSettingsCategories { get; } =
    [
        "champ-select", "custom-spell-selections", "lol-parties-game-select", "parties-settings", "partiesPositionPreferences",
        "lol-perks", "lol-quick-play", "lol-home", SocialCategory,
        .. ClientPreferences.Groups.Keys,
    ];

    private static readonly Dictionary<string, string> ClientCategoryLabels = new(StringComparer.Ordinal)
    {
        ["champ-select"] = "Champ select",
        ["lol-champ-select"] = "Champ select",
        ["custom-spell-selections"] = "Summoner spell choices",
        ["lol-general"] = "General client",
        ["lol-notifications"] = "Notifications",
        ["lol-parties-game-select"] = "Party game selection",
        ["parties-settings"] = "Party settings",
        ["partiesPositionPreferences"] = "Role preferences",
        ["lol-premade-voice"] = "Party voice chat",
        ["lol-perks"] = "Runes preferences",
        ["lol-quick-play"] = "Quick play",
        ["lol-tft"] = "Teamfight Tactics",
        ["lol-chat"] = "Chat and friend alerts",
        [SocialCategory] = "Friends list and chat notifications",
        ["lol-publishing-content"] = "Content language",
        ["lol-collection-champions"] = "Champion collection",
        ["lol-collection-chromas"] = "Chroma collection",
        ["lol-collection-finishers"] = "Finisher collection",
        ["lol-collection-summoner-icons"] = "Icon collection",
        ["lol-collection-wards"] = "Ward collection",
        ["lol-skins-viewer"] = "Skin collection",
        ["lol-home"] = "Home",
        [LocalPrefix + "video"] = "Client window size",
        [LocalPrefix + "lol-audio"] = "Client audio",
        [LocalPrefix + "lol-premade-voice"] = "Microphone levels and noise suppression",
        [LocalPrefix + "lol-user-experience"] = "Client behavior",
    };

    /// <summary>User-facing name of a client preference category; unknown ones get a generic label.</summary>
    public static string ClientCategoryLabel(string category) =>
        ClientCategoryLabels.TryGetValue(category, out var label) ? label : "Other client settings";

    /// <summary>User-facing title of a section, as shown in the editor and main window.</summary>
    public static string Title(SyncSection section) => section switch
    {
        SyncSection.Hotkeys => "Hotkeys",
        SyncSection.Interface => "Interface",
        SyncSection.Game => "Game",
        SyncSection.Sound => "Sound",
        SyncSection.Video => "Graphics",
        SyncSection.RunePages => "Rune pages",
        SyncSection.ItemSets => "Item sets",
        SyncSection.ClientSettings => "Client settings",
        _ => section.ToString(),
    };

    public static SyncSection SectionFor(SettingsKind kind, string section) => kind switch
    {
        SettingsKind.Input => SyncSection.Hotkeys,
        SettingsKind.Video => SyncSection.Video,
        SettingsKind.Game => section switch
        {
            "Volume" or "Voice" => SyncSection.Sound,
            "General" => SyncSection.Game,
            _ => SyncSection.Interface,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
