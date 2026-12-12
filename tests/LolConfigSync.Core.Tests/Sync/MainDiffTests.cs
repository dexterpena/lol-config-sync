using System.Text.Json.Nodes;
using LolConfigSync.Core.Editing;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Sync;
using LolConfigSync.Core.Tests.Fakes;

namespace LolConfigSync.Core.Tests.Sync;

public class MainDiffTests
{
    private const string Puuid = "puuid-alt";
    private static readonly SettingKey Scale = new(SettingsKind.Game, "HUD", "GlobalScale");
    private static readonly SettingKey Volume = new(SettingsKind.Game, "Volume", "MasterVolume");

    private static SetupSnapshot Snapshot(FakeAccountState s) => new()
    {
        GameSettings = s.Game,
        InputSettings = s.Input,
        RunePages = s.Pages,
        ItemSets = s.ItemSets,
        CapturedAt = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero),
    };

    private static (SetupSnapshot Main, SetupSnapshot Current) Pair()
    {
        var main = Snapshot(EngineHarness.MainState());
        var current = Snapshot(EngineHarness.MainState());
        return (main, current);
    }

    [Fact]
    public void Changed_key_appears_with_old_and_new_text()
    {
        var (main, current) = Pair();
        current.GameSettings["HUD"]!["GlobalScale"] = 0.9;

        var item = Assert.Single(MainDiff.Build(main, current, new AppSettings(), new AccountOverrides(), Puuid));

        Assert.Equal(SettingLabels.For(Scale), item.Label);
        Assert.Equal("0.5", item.OldText);
        Assert.Equal("0.9", item.NewText);
        Assert.Equal(Scale, item.Key);
        Assert.Null(item.Part);
        Assert.Equal(SyncSection.Interface, item.Section);
        Assert.Equal("Interface", item.Group);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Review_distinguishes_a_champion_override_from_inheriting_global(bool overrideOnMain)
    {
        var (main, current) = Pair();
        main.HasChampionBindings = current.HasChampionBindings = true;
        (overrideOnMain ? main : current).InputSettings["Quickbinds.Annie"] =
            JsonNode.Parse("""{"evtCastSpell1smart":"0"}""")!.AsObject();
        var settings = new AppSettings();
        var change = Assert.Single(MainDiff.Build(main, current, settings, new AccountOverrides(), Puuid));
        Assert.Contains("Annie", change.Label);
        Assert.Equal("Inherit Global", overrideOnMain ? change.NewText : change.OldText);
        var updated = MainDiff.Apply(main, current, [change], settings);
        Assert.Equal(overrideOnMain ? "" : "0", (string?)updated.InputSettings["Quickbinds.Annie"]!["evtCastSpell1smart"]);
        Assert.Empty(MainDiff.Build(updated, current, settings, new AccountOverrides(), Puuid));
    }

    [Fact]
    public void Booleans_render_as_on_and_off_and_strings_are_unquoted()
    {
        var (main, current) = Pair();
        main.GameSettings["HUD"]!["DrawHealthBars"] = true;
        current.GameSettings["HUD"]!["DrawHealthBars"] = false;
        current.InputSettings["GameEvents"]!["evtCastSpell1"] = "[a]";

        var items = MainDiff.Build(main, current, new AppSettings(), new AccountOverrides(), Puuid);

        var bar = Assert.Single(items, i => i.Key?.Name == "DrawHealthBars");
        Assert.Equal("On", bar.OldText);
        Assert.Equal("Off", bar.NewText);
        var cast = Assert.Single(items, i => i.Key?.Name == "evtCastSpell1");
        Assert.Equal("[q]", cast.OldText);
        Assert.Equal("[a]", cast.NewText);
        Assert.Equal("Hotkeys", cast.Group);
    }

    [Fact]
    public void Disabled_section_and_excluded_key_are_ignored()
    {
        var (main, current) = Pair();
        current.GameSettings["HUD"]!["GlobalScale"] = 0.9;
        current.GameSettings["Volume"]!["MasterVolume"] = 0.8;
        var settings = new AppSettings();
        settings.EnabledSections.Remove(SyncSection.Sound);
        settings.ExcludedKeys.Add(Scale.ToString());

        Assert.Empty(MainDiff.Build(main, current, settings, new AccountOverrides(), Puuid));
        Assert.False(MainDiff.HasDrift(main, current, settings, new AccountOverrides(), Puuid));
    }

    [Fact]
    public void Override_key_is_ignored()
    {
        var (main, current) = Pair();
        current.GameSettings["HUD"]!["GlobalScale"] = 0.9;
        var overrides = new AccountOverrides();
        overrides.Set(Puuid, "Alt#EUW", Scale, 0.9);

        Assert.Empty(MainDiff.Build(main, current, new AppSettings(), overrides, Puuid));
        Assert.Single(MainDiff.Build(main, current, new AppSettings(), overrides, "someone-else"));
    }

    [Fact]
    public void Runes_toggled_off_produce_no_row()
    {
        var main = Snapshot(EngineHarness.MainState());
        var current = Snapshot(EngineHarness.AltState());
        current.GameSettings = (JsonObject)main.GameSettings.DeepClone();
        current.InputSettings = (JsonObject)main.InputSettings.DeepClone();
        current.ItemSets = (JsonArray)main.ItemSets.DeepClone();
        var settings = new AppSettings();
        settings.EnabledSections.Remove(SyncSection.RunePages);

        Assert.Empty(MainDiff.Build(main, current, settings, new AccountOverrides(), Puuid));
    }

    [Fact]
    public void Rune_change_is_one_summary_row()
    {
        var main = Snapshot(EngineHarness.MainState());
        var current = Snapshot(EngineHarness.MainState());
        current.RunePages = Snapshot(EngineHarness.AltState()).RunePages;

        var item = Assert.Single(MainDiff.Build(main, current, new AppSettings(), new AccountOverrides(), Puuid));

        Assert.Equal(SnapshotPart.Runes, item.Part);
        Assert.Null(item.Key);
        Assert.Equal("Rune pages", item.Group);
        Assert.Contains("\"AltPage\" added", item.NewText);
        Assert.Contains("\"MainPage\" removed", item.NewText);
    }

    [Fact]
    public void Rune_summary_lists_edited_added_and_removed_by_name()
    {
        var main = Snapshot(EngineHarness.MainState());
        main.RunePages =
        [
            EngineHarness.Obj("""{"id":1,"name":"Mid AP","primaryStyleId":8100,"subStyleId":8300,"selectedPerkIds":[1]}"""),
            EngineHarness.Obj("""{"id":2,"name":"Old","primaryStyleId":8100,"subStyleId":8300,"selectedPerkIds":[1]}"""),
        ];
        var current = Snapshot(EngineHarness.MainState());
        current.RunePages =
        [
            EngineHarness.Obj("""{"id":9,"name":"Mid AP","primaryStyleId":8100,"subStyleId":8300,"selectedPerkIds":[5]}"""),
            EngineHarness.Obj("""{"id":8,"name":"Jungle","primaryStyleId":8100,"subStyleId":8300,"selectedPerkIds":[1]}"""),
            EngineHarness.Obj("""{"id":7,"name":"Porofessor - Ahri","primaryStyleId":8100,"subStyleId":8300,"selectedPerkIds":[1]}"""),
        ];

        var item = Assert.Single(MainDiff.Build(main, current, new AppSettings(), new AccountOverrides(), Puuid));

        Assert.Equal("\"Mid AP\" edited, \"Jungle\" added, \"Old\" removed", item.NewText);
    }

    [Fact]
    public void Item_set_and_client_changes_are_summary_rows()
    {
        var main = Snapshot(EngineHarness.MainState());
        main.ClientSettings = EngineHarness.Obj("""{"lol-perks":{"data":{"x":1},"schemaVersion":1}}""");
        var current = Snapshot(EngineHarness.MainState());
        current.ItemSets = Snapshot(EngineHarness.AltState()).ItemSets;
        current.ClientSettings = EngineHarness.Obj("""{"lol-perks":{"data":{"x":2},"schemaVersion":1}}""");

        var items = MainDiff.Build(main, current, new AppSettings(), new AccountOverrides(), Puuid);

        Assert.Equal([SnapshotPart.ItemSets, SnapshotPart.Client], items.Select(i => i.Part).ToArray());
        Assert.Contains("\"AltSet\" added", items[0].NewText);
        Assert.Equal("Runes preferences", items[1].NewText);
        Assert.DoesNotContain("lol-perks", items[1].NewText);
        Assert.Equal("Client settings", items[1].Group);
    }

    [Fact]
    public void Client_row_uses_friendly_names_deduplicated_with_fallback()
    {
        var main = Snapshot(EngineHarness.MainState());
        main.ClientSettings = EngineHarness.Obj("""{"champ-select":{"data":1},"lol-champ-select":{"data":1},"lol-tft":{"data":1}}""");
        var current = Snapshot(EngineHarness.MainState());
        current.ClientSettings = EngineHarness.Obj("""{"champ-select":{"data":2},"lol-champ-select":{"data":2},"lol-tft":{"data":2}}""");

        var item = Assert.Single(MainDiff.Build(main, current, new AppSettings(), new AccountOverrides(), Puuid));

        Assert.Equal("Champ select, Teamfight Tactics", item.NewText);
        Assert.Equal("Other client settings", SectionMap.ClientCategoryLabel("something-new"));
        Assert.All(SectionMap.ClientSettingsCategories, c => Assert.NotEqual("Other client settings", SectionMap.ClientCategoryLabel(c)));
    }

    [Fact]
    public void Unreadable_part_on_the_account_is_not_reported_as_drift()
    {
        var (main, current) = Pair();
        current.GameSettings = [];
        current.UnreadableParts = [SnapshotPart.Game];

        Assert.Empty(MainDiff.Build(main, current, new AppSettings(), new AccountOverrides(), Puuid));
    }

    [Fact]
    public void Apply_copies_only_picked_items()
    {
        var (main, current) = Pair();
        current.GameSettings["HUD"]!["GlobalScale"] = 0.9;
        current.GameSettings["Volume"]!["MasterVolume"] = 0.8;
        var settings = new AppSettings();
        var items = MainDiff.Build(main, current, settings, new AccountOverrides(), Puuid);
        Assert.Equal(2, items.Count);

        var result = MainDiff.Apply(main, current, items.Where(i => i.Key == Scale), settings);

        Assert.Equal(0.9, (double)result.GameSettings["HUD"]!["GlobalScale"]!);
        Assert.Equal(0.3, (double)result.GameSettings["Volume"]!["MasterVolume"]!);
        Assert.Equal(0.5, (double)main.GameSettings["HUD"]!["GlobalScale"]!);
    }

    [Fact]
    public void Apply_copies_runes_without_tool_pages()
    {
        var main = Snapshot(EngineHarness.MainState());
        var current = Snapshot(EngineHarness.MainState());
        current.RunePages =
        [
            EngineHarness.Obj("""{"id":8,"name":"Jungle","primaryStyleId":8100,"subStyleId":8300,"selectedPerkIds":[1]}"""),
            EngineHarness.Obj("""{"id":7,"name":"Porofessor - Ahri","primaryStyleId":8100,"subStyleId":8300,"selectedPerkIds":[1]}"""),
        ];
        var settings = new AppSettings();
        var items = MainDiff.Build(main, current, settings, new AccountOverrides(), Puuid);

        var result = MainDiff.Apply(main, current, items, settings);

        Assert.Equal(["Jungle"], result.RunePages.Select(p => p!["name"]!.GetValue<string>()));
    }

    [Fact]
    public void Apply_with_nothing_picked_returns_equal_snapshot()
    {
        var (main, current) = Pair();
        current.GameSettings["HUD"]!["GlobalScale"] = 0.9;

        var result = MainDiff.Apply(main, current, [], new AppSettings());

        Assert.NotSame(main, result);
        Assert.True(JsonNode.DeepEquals(main.GameSettings, result.GameSettings));
        Assert.True(JsonNode.DeepEquals(main.RunePages, result.RunePages));
        Assert.Equal(main.CapturedAt, result.CapturedAt);
    }
}
