using System.Text.Json.Nodes;

namespace LolConfigSync.Core.League;

// The client stores many controls only after the user changes them. Its settings panel
// supplies these defaults when opening a sparse preference document.
internal sealed record ClientPreferences(int Version, JsonObject Defaults, params string[] StoredKeys)
{
    // This category also holds queue visit times and tutorial acknowledgements.
    internal static void RemovePartyHistory(JsonObject? data)
    {
        data?.Remove("lastSeenDateMillisByQueueId");
        data?.Remove("role-swap-ftux-modal-seen");
    }

    private static readonly ClientPreferences Collection = new(1, [],
        "sortingDropdownKey", "groupingDropdownKey", "unownedFilter", "unavailableFilter");

    internal static readonly IReadOnlyDictionary<string, ClientPreferences> Groups =
        new Dictionary<string, ClientPreferences>(StringComparer.Ordinal)
        {
            ["local:video"] = new(1, new() { ["ZoomScale"] = 1 }),
            ["local:lol-audio"] = new(5, new()
            {
                ["masterSoundEnabled"] = true, ["masterVolume"] = 100,
                ["sfxEnabled"] = true, ["sfxVolume"] = 100, ["ambientSfxEnabled"] = true,
                ["pickChampVoEnabled"] = true, ["banChampVoEnabled"] = true,
                ["musicEnabled"] = true, ["musicVolume"] = 100, ["championSelectionMusicEnabled"] = true,
                ["ambienceMusicEnabled"] = true, ["clientAmbienceMusicEnabled"] = true, ["loginMusicEnabled"] = true,
            }, "voiceEnabled", "voiceVolume"),
            ["local:lol-premade-voice"] = new(1, new()
            {
                ["inputVolume"] = 50, ["vadSensitivity"] = 65, ["vadAuto"] = false, ["noiseSuppressionEnabled"] = true,
            }),
            ["local:lol-user-experience"] = new(3, new()
            {
                ["potatoModeEnabled"] = false, ["motionEffectsDisabled"] = false,
                ["closeLeagueClientDuringGame"] = false, ["abilityPreviewsDisabled"] = false,
            }),
            ["lol-publishing-content"] = new(1, new() { ["publishingLocale"] = "auto" }),
            ["lol-general"] = new(1, new() { ["displayLegacyPatchNumbers"] = false, ["uploadCrashReports"] = true }),
            ["lol-notifications"] = new(1, new()
            {
                ["disableEsportsNotifications"] = false, ["blockNonFriendGameInvites"] = false,
                ["disableCollectionsNotifications"] = false,
            }),
            ["lol-chat"] = new(1, new()
            {
                ["chatFilterDisabled"] = false, ["linkClickWarningEnabled"] = true,
                ["moreUnreadsEnabled"] = true, ["friendRequestToastsDisabled"] = false,
            }),
            ["lol-premade-voice"] = new(1, new()
            {
                ["autoJoin"] = true, ["autoJoinTeamVoice"] = true, ["muteOnConnect"] = false,
                ["inputMode"] = "voiceActivity", ["pushToTalkKey"] = "[<Unbound>]", ["pushToTalkTeamKey"] = "[<Unbound>]",
            }, "teamVoiceEnabled", "voiceFontEnabledForParty", "voiceFontEnabledForTeam"),
            ["lol-collection-champions"] = Collection,
            ["lol-collection-chromas"] = Collection,
            ["lol-collection-finishers"] = Collection,
            ["lol-collection-summoner-icons"] = Collection,
            ["lol-collection-wards"] = Collection,
            ["lol-skins-viewer"] = Collection,
            ["lol-champ-select"] = new(1, [], "favorites"),
            ["lol-tft"] = new(1, [], "TFTRandomFavoritesToggle", "iconOverride"),
        };

    internal void CopyStored(JsonObject? source, JsonObject target)
    {
        if (source is null) return;
        foreach (var (key, value) in source)
        {
            if (Defaults.ContainsKey(key) || StoredKeys.Contains(key)) target[key] = value?.DeepClone();
        }
    }
}
