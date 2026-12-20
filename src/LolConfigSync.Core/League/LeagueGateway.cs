using System.Text.Json;
using System.Text.Json.Nodes;
using LolConfigSync.Core.Files;
using LolConfigSync.Core.Lcu;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.Core.League;

/// <summary><see cref="ILeagueGateway"/> over the LCU REST API.</summary>
/// <param name="configDir">League's Config folder. When given, game and hotkey settings also include the keys the API leaves out.</param>
public sealed class LeagueGateway(ILcuClient lcu, string? configDir = null) : ILeagueGateway
{
    private readonly Lazy<JsonObject> _defaultHotkeys = new(() => InstalledHotkeyDefaults.Read(configDir));
    public const string ChatSettings = "/lol-chat/v1/settings";
    private static readonly ClientPreferences SocialPreferences = new(1, [], "sortBy", "chatGroupOffline",
        "chatGroupMobile", "chatGroupDiscord", "chatGBG", "messageNotificationsEnabled", "showWhenTypingEnabled",
        "bounceDockIconEnabled");

    public const string CurrentSummoner = "/lol-summoner/v1/current-summoner";
    public const string GameflowPhase = "/lol-gameflow/v1/gameflow-phase";
    public const string GameSettings = "/lol-game-settings/v1/game-settings";
    public const string GameSettingsReady = "/lol-game-settings/v1/ready";
    public const string InputSettings = "/lol-game-settings/v1/input-settings";
    public const string SaveSettings = "/lol-game-settings/v1/save";
    public const string RunePages = "/lol-perks/v1/pages";
    public const string RuneInventory = "/lol-perks/v1/inventory";
    public const string ItemSetsPrefix = "/lol-item-sets/v1/item-sets/";
    public const string ClientSettingsPrefix = "/lol-settings/v2/account/LCUPreferences/";
    public const string LocalSettingsPrefix = "/lol-settings/v2/local/";

    public async Task<Account?> GetCurrentAccountAsync(CancellationToken ct = default) =>
        ToAccount(await GetOrNullAsync(CurrentSummoner, ct).ConfigureAwait(false));

    /// <summary>Maps a <c>current-summoner</c> payload to an <see cref="Account"/>; null when nobody is logged in.</summary>
    public static Account? ToAccount(JsonNode? node)
    {
        if (node is not JsonObject summoner || summoner["puuid"]?.GetValueKind() != System.Text.Json.JsonValueKind.String) return null;
        var puuid = summoner["puuid"]!.GetValue<string>();
        if (string.IsNullOrEmpty(puuid)) return null;
        var riotId = $"{Text(summoner, "gameName")}#{Text(summoner, "tagLine")}";
        return new Account(puuid, riotId, Number<long>(summoner, "summonerId"), Number<int>(summoner, "profileIconId"),
            Number<int>(summoner, "summonerLevel"));
    }

    public async Task<byte[]?> GetProfileIconAsync(int iconId, CancellationToken ct = default)
    {
        try
        {
            return await lcu.GetBytesAsync($"/lol-game-data/assets/v1/profile-icons/{iconId}.jpg", ct).ConfigureAwait(false);
        }
        catch (LcuException)
        {
            return null;
        }
    }

    private static string Text(JsonObject o, string key) =>
        o[key]?.GetValueKind() == System.Text.Json.JsonValueKind.String ? o[key]!.GetValue<string>() : "";

    private static T Number<T>(JsonObject o, string key) where T : struct =>
        o[key]?.GetValueKind() == System.Text.Json.JsonValueKind.Number ? o[key]!.GetValue<T>() : default;

    public async Task<string> GetGameflowPhaseAsync(CancellationToken ct = default) =>
        (await lcu.GetAsync(GameflowPhase, ct).ConfigureAwait(false))?.GetValue<string>() ?? "Unknown";

    /// <summary>A missing endpoint counts as ready, so an older or newer client never blocks syncing forever.</summary>
    public async Task<bool> IsGameSettingsReadyAsync(CancellationToken ct = default) =>
        (await GetOrNullAsync(GameSettingsReady, ct).ConfigureAwait(false)) is not { } node
        || node.GetValueKind() != System.Text.Json.JsonValueKind.False;

    public async Task<JsonObject> GetGameSettingsAsync(CancellationToken ct = default)
    {
        var game = await GetObjectAsync(GameSettings, ct).ConfigureAwait(false);
        SectionMap.SeparateGraphics(game);
        return ConfigExtras.Overlay(game, ConfigFile("game.cfg"), out _);
    }
    public Task PatchGameSettingsAsync(JsonObject settings, CancellationToken ct = default) => lcu.SendAsync(HttpMethod.Patch, GameSettings, settings, ct);
    public bool HasChampionBindingFiles { get; private set; }
    public async Task<JsonObject> GetInputSettingsAsync(CancellationToken ct = default)
    {
        var saved = ConfigExtras.Overlay(await GetObjectAsync(InputSettings, ct).ConfigureAwait(false), ConfigFile("input.ini"), out var readProfile);
        var effective = (JsonObject)_defaultHotkeys.Value.DeepClone();
        SettingsDiff.MergeInto(effective, saved);
        SectionMap.RemoveExcludedExtras(effective);
        HasChampionBindingFiles = readProfile;
        return InputNormalizer.Normalize(effective);
    }
    public Task PatchInputSettingsAsync(JsonObject settings, CancellationToken ct = default) => lcu.SendAsync(HttpMethod.Patch, InputSettings, settings, ct);
    public Task SaveGameSettingsAsync(CancellationToken ct = default) => lcu.SendAsync(HttpMethod.Post, SaveSettings, null, ct);

    public async Task<JsonArray> GetEditableRunePagesAsync(CancellationToken ct = default)
    {
        var pages = await lcu.GetAsync(RunePages, ct).ConfigureAwait(false) as JsonArray ?? throw new JsonException("Expected the account's rune pages.");
        return [.. pages
            .OfType<JsonObject>()
            .Where(p => p["isEditable"]?.GetValue<bool>() == true && p["isDeletable"]?.GetValue<bool>() == true)
            .Select(p => p.DeepClone())];
    }

    public async Task<int> GetRunePageCapacityAsync(CancellationToken ct = default) =>
        (await lcu.GetAsync(RuneInventory, ct).ConfigureAwait(false))?["ownedPageCount"]?.GetValue<int>() ?? throw new JsonException("Missing rune page capacity.");

    public Task DeleteRunePageAsync(long id, CancellationToken ct = default) => lcu.SendAsync(HttpMethod.Delete, $"{RunePages}/{id}", null, ct);
    public Task CreateRunePageAsync(JsonObject page, CancellationToken ct = default) => lcu.SendAsync(HttpMethod.Post, RunePages, page, ct);

    public async Task<JsonArray> GetItemSetsAsync(Account account, CancellationToken ct = default)
    {
        var node = await lcu.GetAsync(ItemSetsPath(account), ct).ConfigureAwait(false);
        return node?["itemSets"]?.DeepClone() as JsonArray ?? throw new JsonException("Expected the account's item sets.");
    }

    public Task PutItemSetsAsync(Account account, JsonArray sets, CancellationToken ct = default) =>
        lcu.SendAsync(HttpMethod.Put, ItemSetsPath(account), new JsonObject
        {
            ["accountId"] = account.SummonerId,
            ["itemSets"] = sets.DeepClone(),
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        }, ct);

    public async Task<JsonObject?> GetClientSettingAsync(string category, CancellationToken ct = default)
    {
        var path = PreferencePath(category);
        if (await GetOrNullAsync(path, ct).ConfigureAwait(false) is not JsonObject full) return null;
        if (category == "lol-parties-game-select") ClientPreferences.RemovePartyHistory(full["data"] as JsonObject);
        if (category == SectionMap.SocialCategory)
        {
            var roster = new JsonObject();
            SocialPreferences.CopyStored(full, roster);
            return new JsonObject { ["data"] = roster, ["schemaVersion"] = 1 };
        }
        if (!ClientPreferences.Groups.TryGetValue(category, out var group)) return full;
        var version = full["schemaVersion"]?.GetValue<int>() ?? 0;
        var data = version <= group.Version ? (JsonObject)group.Defaults.DeepClone() : new JsonObject();
        group.CopyStored(full["data"] as JsonObject, data);
        return new JsonObject { ["data"] = data, ["schemaVersion"] = Math.Max(version, group.Version) };
    }

    public async Task PatchClientSettingAsync(string category, JsonObject value, CancellationToken ct = default)
    {
        var path = PreferencePath(category);
        if (category == "lol-parties-game-select")
        {
            value = (JsonObject)value.DeepClone();
            ClientPreferences.RemovePartyHistory(value["data"] as JsonObject);
        }
        if (category == SectionMap.SocialCategory)
        {
            // This PUT replaces the whole chat document. Retain the target's own conversations and status.
            var current = await GetObjectAsync(path, ct).ConfigureAwait(false);
            SocialPreferences.CopyStored(value["data"] as JsonObject, current);
            await lcu.SendAsync(HttpMethod.Put, path, current, ct).ConfigureAwait(false);
            return;
        }
        if (ClientPreferences.Groups.TryGetValue(category, out var group))
        {
            var current = await GetOrNullAsync(path, ct).ConfigureAwait(false) as JsonObject;
            var merged = current?["data"] as JsonObject ?? [];
            group.CopyStored(value["data"] as JsonObject, merged);
            value = new JsonObject
            {
                ["data"] = merged.DeepClone(),
                ["schemaVersion"] = Math.Max(current?["schemaVersion"]?.GetValue<int>() ?? 0,
                    value["schemaVersion"]?.GetValue<int>() ?? group.Version),
            };
        }
        await lcu.SendAsync(HttpMethod.Patch, path, value, ct).ConfigureAwait(false);
    }

    private static string PreferencePath(string category) => category == SectionMap.SocialCategory ? ChatSettings :
        SectionMap.IsLocalCategory(category) ? LocalSettingsPrefix + category[SectionMap.LocalPrefix.Length..] :
        ClientSettingsPrefix + category;

    private string? ConfigFile(string name) => configDir is null ? null : Path.Combine(configDir, name);

    private static string ItemSetsPath(Account account) => $"{ItemSetsPrefix}{account.SummonerId}/sets";

    private async Task<JsonObject> GetObjectAsync(string path, CancellationToken ct) =>
        await lcu.GetAsync(path, ct).ConfigureAwait(false) as JsonObject ?? throw new JsonException($"Expected settings at {path}.");

    private async Task<JsonNode?> GetOrNullAsync(string path, CancellationToken ct)
    {
        try
        {
            return await lcu.GetAsync(path, ct).ConfigureAwait(false);
        }
        catch (LcuException e) when (e.StatusCode == 404)
        {
            return null;
        }
    }
}
