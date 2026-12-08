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

    /// <summary>Client preference categories worth syncing; everything else is per-account history or tooltip flags.</summary>
    public static IReadOnlyList<string> ClientSettingsCategories { get; } =
    [
        "champ-select", "lol-champ-select", "custom-spell-selections", "lol-general", "lol-notifications",
        "lol-parties-game-select", "parties-settings", "partiesPositionPreferences", "lol-premade-voice",
        "lol-perks", "lol-quick-play", "lol-tft",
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
