using System.Text.Json;
using System.Text.Json.Nodes;
using LolConfigSync.Core.Editing;
using LolConfigSync.Core.Model;

namespace LolConfigSync.Core.Sync;

/// <summary>
/// One difference between the main setup and an account. Exactly one of <paramref name="Key"/> (a key/value setting)
/// or <paramref name="Part"/> (Runes, ItemSets or Client, shown as one summary row) is set.
/// </summary>
public sealed record DiffItem(SyncSection Section, string Group, string Label, string? OldText, string? NewText, SettingKey? Key, SnapshotPart? Part);

/// <summary>Finds what an account has changed compared with the main setup, and copies chosen changes into a main setup.</summary>
public static class MainDiff
{
    private static readonly SettingsKind[] Kinds = [SettingsKind.Game, SettingsKind.Input, SettingsKind.Video];

    /// <summary>
    /// What differs in <paramref name="current"/> from <paramref name="main"/>, limited to synced sections and keys
    /// and leaving out the account's own values. Settings the account doesn't have, and parts that couldn't be read
    /// from it, are not differences.
    /// </summary>
    public static IReadOnlyList<DiffItem> Build(SetupSnapshot main, SetupSnapshot current, AppSettings settings, AccountOverrides overrides, string puuid)
    {
        var keyItems = new List<DiffItem>();
        foreach (var kind in Kinds)
        {
            if (Unreadable(current, KindPart(kind))) continue;
            var source = main.Settings(kind);
            var actual = current.Settings(kind);
            if (kind == SettingsKind.Input && main.HasChampionBindings && current.HasChampionBindings)
            {
                source = (JsonObject)source.DeepClone();
                actual = (JsonObject)actual.DeepClone();
                InputNormalizer.AddInherited(source, actual);
                InputNormalizer.AddInherited(actual, source);
            }
            var wanted = SettingsFilter.Apply(source, kind, settings);
            if (kind == SettingsKind.Input)
            {
                wanted = overrides.ApplyTo(wanted, kind, puuid);
                SettingsFilter.SkipConflictingModeShortcuts(wanted, actual);
            }
            foreach (var (section, node) in wanted)
            {
                if (node is not JsonObject values) continue;
                foreach (var (name, mainValue) in values)
                {
                    var key = new SettingKey(kind, section, name);
                    if (overrides.Has(puuid, key)) continue;
                    if (actual[section] is not JsonObject currentValues || !currentValues.ContainsKey(name)) continue;
                    var currentValue = currentValues[name];
                    if (JsonNode.DeepEquals(mainValue, currentValue)) continue;

                    var syncSection = SectionMap.SectionFor(kind, section);
                    string Show(JsonNode? value) => kind == SettingsKind.Input && InputNormalizer.IsChampionSection(section)
                        && Text(value).Length == 0 ? "Inherit Global" : Text(value);
                    keyItems.Add(new DiffItem(syncSection, SectionMap.Title(syncSection), SettingLabels.For(key), Show(mainValue), Show(currentValue), key, null));
                }
            }
        }

        var items = keyItems
            .OrderBy(i => i.Section)
            .ThenBy(i => SettingLabels.Rank(i.Key!.Value))
            .ThenBy(i => i.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (settings.IsEnabled(SyncSection.RunePages) && !Unreadable(current, SnapshotPart.Runes))
        {
            var mainPages = RunePagePlanner.WithoutToolPages(main.RunePages, settings.ToolRunePagePrefixes);
            var currentPages = RunePagePlanner.WithoutToolPages(current.RunePages, settings.ToolRunePagePrefixes);
            if (!RunePagePlanner.SamePages(mainPages, currentPages))
            {
                var summary = Summarize(mainPages, currentPages, (a, b) => RunePagePlanner.SamePages([a.DeepClone()], [b.DeepClone()]));
                items.Add(PartItem(SyncSection.RunePages, "Rune pages", SnapshotPart.Runes, summary));
            }
        }

        if (settings.IsEnabled(SyncSection.ItemSets) && !Unreadable(current, SnapshotPart.ItemSets)
            && !JsonNode.DeepEquals(main.ItemSets, current.ItemSets))
        {
            items.Add(PartItem(SyncSection.ItemSets, "Item sets", SnapshotPart.ItemSets,
                Summarize(main.ItemSets, current.ItemSets, JsonNode.DeepEquals)));
        }

        if (settings.IsEnabled(SyncSection.ClientSettings) && !Unreadable(current, SnapshotPart.Client))
        {
            var changed = SectionMap.ClientSettingsCategories
                .Where(c => !JsonNode.DeepEquals(main.ClientSettings[c], current.ClientSettings[c]))
                .ToList();
            if (changed.Count > 0) items.Add(PartItem(SyncSection.ClientSettings, "Client settings", SnapshotPart.Client, string.Join(", ", changed.Select(SectionMap.ClientCategoryLabel).Distinct())));
        }
        return items;
    }

    public static bool HasDrift(SetupSnapshot main, SetupSnapshot current, AppSettings settings, AccountOverrides overrides, string puuid) =>
        Build(main, current, settings, overrides, puuid).Count > 0;

    /// <summary>A copy of <paramref name="main"/> with the picked differences taken from <paramref name="current"/>.</summary>
    public static SetupSnapshot Apply(SetupSnapshot main, SetupSnapshot current, IEnumerable<DiffItem> picked, AppSettings settings)
    {
        var result = main.DeepClone();
        foreach (var item in picked)
        {
            if (item.Key is { } key)
            {
                var value = (current.Settings(key.Kind)[key.Section] as JsonObject)?[key.Name];
                if (result.Settings(key.Kind)[key.Section] is not JsonObject section)
                {
                    section = [];
                    result.Settings(key.Kind)[key.Section] = section;
                }
                section[key.Name] = value is null && key.Kind == SettingsKind.Input && InputNormalizer.IsChampionSection(key.Section)
                    ? JsonValue.Create("") : value?.DeepClone();
                continue;
            }

            switch (item.Part)
            {
                case SnapshotPart.Runes:
                    result.RunePages = RunePagePlanner.WithoutToolPages(current.RunePages, settings.ToolRunePagePrefixes);
                    break;
                case SnapshotPart.ItemSets:
                    result.ItemSets = (JsonArray)current.ItemSets.DeepClone();
                    break;
                case SnapshotPart.Client:
                    result.ClientSettings = (JsonObject)current.ClientSettings.DeepClone();
                    break;
            }
        }
        return result;
    }

    private static DiffItem PartItem(SyncSection section, string title, SnapshotPart part, string summary) =>
        new(section, title, title, null, summary, null, part);

    private static bool Unreadable(SetupSnapshot snapshot, SnapshotPart part) => snapshot.UnreadableParts?.Contains(part) == true;

    private static SnapshotPart KindPart(SettingsKind kind) => kind switch
    {
        SettingsKind.Game => SnapshotPart.Game,
        SettingsKind.Input => SnapshotPart.Input,
        _ => SnapshotPart.Video,
    };

    private static string Text(JsonNode? value) => value?.GetValueKind() switch
    {
        null or JsonValueKind.Null => "",
        JsonValueKind.True => "On",
        JsonValueKind.False => "Off",
        JsonValueKind.String => value.GetValue<string>(),
        _ => value.ToJsonString().Trim('"'),
    };

    /// <summary>
    /// Describes list changes by name, e.g. <c>"Mid AP" edited, "Jungle" added, "Old" removed</c>.
    /// Items with the same name are paired in order.
    /// </summary>
    private static string Summarize(JsonArray mainItems, JsonArray currentItems, Func<JsonNode, JsonNode, bool> same)
    {
        var mainByName = mainItems.OfType<JsonObject>().ToLookup(Name);
        var currentByName = currentItems.OfType<JsonObject>().ToLookup(Name);
        var names = mainItems.OfType<JsonObject>().Select(Name).Concat(currentItems.OfType<JsonObject>().Select(Name)).Distinct().ToList();

        List<string> edited = [], added = [], removed = [];
        foreach (var name in names)
        {
            var before = mainByName[name].ToList();
            var after = currentByName[name].ToList();
            for (var i = 0; i < Math.Max(before.Count, after.Count); i++)
            {
                if (i >= before.Count) added.Add($"\"{name}\" added");
                else if (i >= after.Count) removed.Add($"\"{name}\" removed");
                else if (!same(before[i], after[i])) edited.Add($"\"{name}\" edited");
            }
        }

        var parts = edited.Concat(added).Concat(removed).ToList();
        return parts.Count > 0 ? string.Join(", ", parts) : "Order changed";
    }

    private static string Name(JsonObject item) =>
        item["name"]?.GetValueKind() == JsonValueKind.String ? item["name"]!.GetValue<string>()
        : item["title"]?.GetValueKind() == JsonValueKind.String ? item["title"]!.GetValue<string>()
        : "(unnamed)";
}
