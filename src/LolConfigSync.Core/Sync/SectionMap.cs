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
    };

    /// <summary>True when a key found only in the config files (not offered by the client's settings API) is worth syncing.</summary>
    public static bool IsSyncableExtra(string section, string name)
    {
        if (VideoKeys.TryGetValue(section, out var video) && video.Contains(name)) return false;
        return !(ExtraKeyExclusions.TryGetValue(section, out var excluded) && (excluded.Contains("*") || excluded.Contains(name)));
    }

    /// <summary>
    /// The client's own per-PC preferences worth syncing, and which keys of each. Machine-specific values (the chosen
    /// microphone, the detected hardware) are left out.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> LocalClientKeys { get; } = new Dictionary<string, string[]>
    {
        ["video"] = ["ZoomScale"],
        ["lol-audio"] = ["musicEnabled"],
        ["lol-premade-voice"] = ["inputVolume", "vadSensitivity"],
        ["lol-user-experience"] = ["closeLeagueClientDuringGame"],
    };

    public static bool IsLocalCategory(string category) => category.StartsWith(LocalPrefix, StringComparison.Ordinal);

    /// <summary>Client preference categories worth syncing (account ones, then per-PC ones); everything else is per-account history or tooltip flags.</summary>
    public static IReadOnlyList<string> ClientSettingsCategories { get; } =
    [
        "champ-select", "lol-champ-select", "custom-spell-selections", "lol-general", "lol-notifications",
        "lol-parties-game-select", "parties-settings", "partiesPositionPreferences", "lol-premade-voice",
        "lol-perks", "lol-quick-play", "lol-tft", "lol-chat", "lol-home",
        .. LocalClientKeys.Keys.Select(k => LocalPrefix + k),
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
        ["lol-chat"] = "Chat filter",
        ["lol-home"] = "Home",
        [LocalPrefix + "video"] = "Client window size",
        [LocalPrefix + "lol-audio"] = "Client music",
        [LocalPrefix + "lol-premade-voice"] = "Voice input levels",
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
