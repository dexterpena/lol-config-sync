using System.Text.Json.Nodes;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Sync;
using LolConfigSync.Core.Tests.Fakes;

namespace LolConfigSync.Core.Tests.League;

public sealed class ConfigExtrasTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lcs-extras-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLcuClient _lcu = new();

    public ConfigExtrasTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private LeagueGateway Gateway => new(_lcu, _dir);

    private void WriteCfg(string text) => File.WriteAllText(Path.Combine(_dir, "game.cfg"), text);

    [Fact]
    public async Task Game_settings_include_file_keys_the_api_leaves_out()
    {
        WriteCfg("[HUD]\r\nGlobalScale=0.5000\r\nShowFPSAndLatency=1\r\n[Accessibility]\r\nColorContrast=0.5000\r\n");
        _lcu.Responses["/lol-game-settings/v1/game-settings"] = """{"HUD":{"GlobalScale":0.5}}""";

        var settings = await Gateway.GetGameSettingsAsync();

        Assert.Equal("""{"HUD":{"GlobalScale":0.5,"ShowFPSAndLatency":"1"},"Accessibility":{"ColorContrast":"0.5000"}}""", settings.ToJsonString());
    }

    [Fact]
    public async Task The_api_value_wins_over_the_file()
    {
        WriteCfg("[HUD]\r\nGlobalScale=0.1000\r\n");
        _lcu.Responses["/lol-game-settings/v1/game-settings"] = """{"HUD":{"GlobalScale":0.5}}""";

        Assert.Equal(0.5, (await Gateway.GetGameSettingsAsync())["HUD"]!["GlobalScale"]!.GetValue<double>());
    }

    [Fact]
    public async Task Machine_specific_and_graphics_keys_are_left_out()
    {
        WriteCfg("[General]\r\nWidth=2560\r\nCfgVersion=16.24\r\nSystemMouseSpeed=0\r\nEnableLightFx=0\r\n[Mobile]\r\nSelectedQueue=1090\r\n"
               + "[Voice]\r\nInputDevice=Default System Device\r\nInputVolume=0.5000\r\n[Performance]\r\nShadowQuality=4\r\n");
        _lcu.Responses["/lol-game-settings/v1/game-settings"] = "{}";

        var settings = await Gateway.GetGameSettingsAsync();

        Assert.Equal("""{"General":{"EnableLightFx":"0"},"Voice":{"InputVolume":"0.5000"}}""", settings.ToJsonString());
    }

    [Fact]
    public async Task Missing_config_file_returns_the_api_settings_unchanged()
    {
        _lcu.Responses["/lol-game-settings/v1/game-settings"] = """{"HUD":{"GlobalScale":0.5}}""";

        Assert.Equal("""{"HUD":{"GlobalScale":0.5}}""", (await Gateway.GetGameSettingsAsync()).ToJsonString());
    }

    [Fact]
    public async Task Without_a_config_folder_only_the_api_is_read()
    {
        _lcu.Responses["/lol-game-settings/v1/game-settings"] = """{"HUD":{"GlobalScale":0.5}}""";

        Assert.Equal("""{"HUD":{"GlobalScale":0.5}}""", (await new LeagueGateway(_lcu).GetGameSettingsAsync()).ToJsonString());
    }

    [Fact]
    public async Task Input_settings_include_extras_and_read_empty_hotkeys_as_unbound()
    {
        File.WriteAllText(Path.Combine(_dir, "input.ini"), "[WASD]\r\nPlayerPingCursorDanger=[<Unbound>]\r\n");
        _lcu.Responses["/lol-game-settings/v1/input-settings"] = """{"GameEvents":{"evtToggleMinionHealthBars":""}}""";

        var input = await Gateway.GetInputSettingsAsync();

        Assert.Equal("[<Unbound>]", input["GameEvents"]!["evtToggleMinionHealthBars"]!.GetValue<string>());
        Assert.Equal("[<Unbound>]", input["WASD"]!["PlayerPingCursorDanger"]!.GetValue<string>());
    }

    [Fact]
    public void Snapshots_store_empty_hotkeys_as_unbound()
    {
        var snapshot = new SetupSnapshot { InputSettings = JsonNode.Parse("""{"GameEvents":{"evtRecall":"","evtOpenShop":"[p]"}}""")!.AsObject() };

        Assert.Equal("[<Unbound>]", snapshot.InputSettings["GameEvents"]!["evtRecall"]!.GetValue<string>());
        Assert.Equal("[p]", snapshot.InputSettings["GameEvents"]!["evtOpenShop"]!.GetValue<string>());
        Assert.Equal("[<Unbound>]", snapshot.DeepClone().InputSettings["GameEvents"]!["evtRecall"]!.GetValue<string>());
    }

    [Fact]
    public void Champion_clear_survives_save_and_reload_alongside_an_explicit_unbind()
    {
        var snapshot = new SetupSnapshot
        {
            HasChampionBindings = true,
            InputSettings = JsonNode.Parse("""{"Quickbinds.Annie":{"evtCastSpell1smart":""},"GameEvents.Annie":{"evtCastSpell2":"[<Unbound>]"},"GameEvents":{"evtCastSpell1":""}}""")!.AsObject(),
        }.DeepClone();
        Assert.Equal("", (string?)snapshot.InputSettings["Quickbinds.Annie"]!["evtCastSpell1smart"]);
        Assert.Equal(InputNormalizer.Unbound, (string?)snapshot.InputSettings["GameEvents.Annie"]!["evtCastSpell2"]);
        Assert.Equal(InputNormalizer.Unbound, (string?)snapshot.InputSettings["GameEvents"]!["evtCastSpell1"]);
        var key = new SettingKey(SettingsKind.Input, "Quickbinds.Annie", "evtCastSpell1smart");
        Assert.Equal(key, SettingKey.Parse(key.ToString()));
    }

    [Fact]
    public async Task Local_client_preferences_expose_only_the_synced_keys()
    {
        _lcu.Responses["/lol-settings/v2/local/lol-premade-voice"] =
            """{"data":{"currentCaptureDeviceHandle":"Default System Device","inputVolume":50,"vadSensitivity":65},"schemaVersion":1}""";

        var value = await Gateway.GetClientSettingAsync("local:lol-premade-voice");

        Assert.Equal("""{"data":{"inputVolume":50,"vadSensitivity":65,"vadAuto":false,"noiseSuppressionEnabled":true},"schemaVersion":1}""", value!.ToJsonString());
    }

    [Fact]
    public async Task Local_client_preferences_are_written_on_top_of_what_this_pc_has()
    {
        _lcu.Responses["/lol-settings/v2/local/lol-premade-voice"] =
            """{"data":{"currentCaptureDeviceHandle":"USB Mic","inputVolume":10,"vadSensitivity":20},"schemaVersion":1}""";

        await Gateway.PatchClientSettingAsync("local:lol-premade-voice", JsonNode.Parse(
            """{"data":{"inputVolume":50,"vadSensitivity":65,"somethingElse":true},"schemaVersion":1}""")!.AsObject());

        var (method, path, body) = Assert.Single(_lcu.Sent);
        Assert.Equal(HttpMethod.Patch, method);
        Assert.Equal("/lol-settings/v2/local/lol-premade-voice", path);
        Assert.Equal("""{"data":{"currentCaptureDeviceHandle":"USB Mic","inputVolume":50,"vadSensitivity":65},"schemaVersion":1}""", body);
    }

    [Fact]
    public async Task Account_client_preferences_still_use_the_account_store()
    {
        _lcu.Responses["/lol-settings/v2/account/LCUPreferences/lol-chat"] = """{"data":{"chatFilterDisabled":true},"schemaVersion":1}""";

        Assert.True((await Gateway.GetClientSettingAsync("lol-chat"))!["data"]!["chatFilterDisabled"]!.GetValue<bool>());
        await Gateway.PatchClientSettingAsync("lol-chat", JsonNode.Parse("""{"data":{"chatFilterDisabled":false},"schemaVersion":1}""")!.AsObject());
        Assert.Equal("/lol-settings/v2/account/LCUPreferences/lol-chat", Assert.Single(_lcu.Sent).Path);
    }

    [Fact]
    public async Task Sparse_audio_preferences_capture_effective_defaults_for_an_account_with_custom_levels()
    {
        _lcu.Responses["/lol-settings/v2/local/lol-audio"] = """{"data":{"musicEnabled":false},"schemaVersion":5}""";
        var value = await Gateway.GetClientSettingAsync("local:lol-audio");
        Assert.False((bool)value!["data"]!["musicEnabled"]!);
        Assert.Equal(100, (int)value["data"]!["masterVolume"]!);
        Assert.True((bool)value["data"]!["banChampVoEnabled"]!);
    }

    [Fact]
    public async Task Installed_practice_shortcuts_fill_absent_bindings_and_respect_explicit_unbinds()
    {
        var config = Directory.CreateDirectory(Path.Combine(_dir, "Config")).FullName;
        var assets = Directory.CreateDirectory(Path.Combine(_dir, "Game", "DATA", "FINAL")).FullName;
        var ini = System.Text.Encoding.UTF8.GetBytes("[PracticeToolEvents]\nevtPracticeToolIncGold=[Shift][t]\nevtPracticeToolTeleport=[Shift][s]\n");
        using var compressor = new ZstdSharp.Compressor();
        var compressed = compressor.Wrap(ini).ToArray();
        using (var writer = new BinaryWriter(File.Create(Path.Combine(assets, "DATA.wad.client"))))
        {
            writer.Write(new byte[] { (byte)'R', (byte)'W', 3, 4 });
            writer.BaseStream.Position = 268;
            writer.Write(1);
            writer.Write(0xedc2038c3cd43b28UL);
            writer.Write(304);
            writer.Write(compressed.Length);
            writer.Write(ini.Length);
            writer.Write((byte)3);
            writer.BaseStream.Position = 304;
            writer.Write(compressed);
        }
        _lcu.Responses[LeagueGateway.InputSettings] = """{"PracticeToolEvents":{"evtPracticeToolTeleport":""}}""";
        var input = await new LeagueGateway(_lcu, config).GetInputSettingsAsync();
        Assert.Equal("[Shift][t]", (string?)input["PracticeToolEvents"]!["evtPracticeToolIncGold"]);
        Assert.Equal(InputNormalizer.Unbound, (string?)input["PracticeToolEvents"]!["evtPracticeToolTeleport"]);
    }

    [Fact]
    public async Task Graphics_keys_have_one_owner_in_live_and_legacy_settings()
    {
        _lcu.Responses[LeagueGateway.GameSettings] = """{"General":{"WindowMode":2,"CursorScale":0.5}}""";
        Assert.Equal("""{"General":{"CursorScale":0.5}}""", (await Gateway.GetGameSettingsAsync()).ToJsonString());
        var old = new SetupSnapshot
        {
            GameSettings = JsonNode.Parse("""{"General":{"WindowMode":2,"Width":1600}}""")!.AsObject(),
            VideoSettings = JsonNode.Parse("""{"General":{"Width":"1920"}}""")!.AsObject(),
        }.DeepClone();
        Assert.Empty(old.GameSettings);
        Assert.Equal("1920", (string?)old.VideoSettings["General"]!["Width"]);
        Assert.Equal("2", (string?)old.VideoSettings["General"]!["WindowMode"]);
    }

    [Fact]
    public async Task Persisted_only_settings_fill_gaps_in_the_matching_file()
    {
        File.WriteAllText(Path.Combine(_dir, "PersistedSettings.json"), """
            {"files":[{"name":"Game.cfg","sections":[{"name":"HUD","settings":[
                {"name":"ObjectTooltips","value":"1"},{"name":"GlobalScale","value":"0.1"}]}]},
                {"name":"Input.ini","sections":[{"name":"GameEvents","settings":[{"name":"evtToggleFogOfWar","value":""}]}]}]}
            """);
        WriteCfg("[HUD]\nGlobalScale=0.8\n");
        _lcu.Responses[LeagueGateway.GameSettings] = "{}";
        _lcu.Responses[LeagueGateway.InputSettings] = "{}";
        Assert.Equal("""{"HUD":{"GlobalScale":"0.8","ObjectTooltips":"1"}}""", (await Gateway.GetGameSettingsAsync()).ToJsonString());
        Assert.Equal(InputNormalizer.Unbound, (string?)(await Gateway.GetInputSettingsAsync())["GameEvents"]!["evtToggleFogOfWar"]);
    }

    [Fact]
    public async Task Friend_list_preferences_preserve_target_conversations()
    {
        _lcu.Responses[LeagueGateway.ChatSettings] = """{"sortBy":"availability","closed-conversations":{"target":1}}""";
        var snapshot = await Gateway.GetClientSettingAsync(SectionMap.SocialCategory);
        Assert.Equal("""{"sortBy":"availability"}""", snapshot!["data"]!.ToJsonString());
        await Gateway.PatchClientSettingAsync(SectionMap.SocialCategory, JsonNode.Parse("""
            {"data":{"sortBy":"alphabetical","closed-conversations":{"source":2}}}
            """)!.AsObject());
        var request = Assert.Single(_lcu.Sent);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("""{"sortBy":"alphabetical","closed-conversations":{"target":1}}""", request.Body);
    }

    [Fact]
    public async Task Collection_filters_do_not_copy_visit_history_or_downgrade_a_fresh_account()
    {
        const string category = "lol-collection-wards";
        const string path = LeagueGateway.ClientSettingsPrefix + category;
        _lcu.Responses[path] = """{"data":{"sortingDropdownKey":"name","lastVisitTime":123},"schemaVersion":1}""";
        var snapshot = await Gateway.GetClientSettingAsync(category);
        Assert.Equal("""{"sortingDropdownKey":"name"}""", snapshot!["data"]!.ToJsonString());
        _lcu.Responses[path] = """{"data":null,"schemaVersion":0}""";
        await Gateway.PatchClientSettingAsync(category, snapshot);
        Assert.Equal("""{"data":{"sortingDropdownKey":"name"},"schemaVersion":1}""", Assert.Single(_lcu.Sent).Body);
    }

    [Fact]
    public async Task Internal_hud_mouse_bindings_are_excluded_from_reads_and_legacy_snapshots()
    {
        File.WriteAllText(Path.Combine(_dir, "input.ini"),
            "[HUDEvents]\r\nevtOnUIMouse1=[Button 1],[Ctrl] [Button 1]\r\nevntHudMoveableSelect=[Button 1]\r\nevtTogglePlayerStats=[Ctrl][c]\r\n");
        _lcu.Responses[LeagueGateway.InputSettings] = """{"HUDEvents":{"evtTogglePlayerStats":"[Ctrl][c]"}}""";

        var input = await Gateway.GetInputSettingsAsync();
        var hud = input["HUDEvents"]!.AsObject();
        Assert.False(hud.ContainsKey("evtOnUIMouse1"));
        Assert.False(hud.ContainsKey("evntHudMoveableSelect"));
        Assert.Equal("[Ctrl][c]", (string?)hud["evtTogglePlayerStats"]);

        var legacy = new SetupSnapshot
        {
            InputSettings = JsonNode.Parse("""{"HUDEvents":{"evtOnUIMouse1":"[Button 1],[Ctrl] [Button 1]","evntHudMoveableSelect":"[Button 1]","evtTogglePlayerStats":"[Ctrl][c]"}}""")!.AsObject(),
        }.DeepClone();
        var cleanedHud = legacy.InputSettings["HUDEvents"]!.AsObject();
        Assert.False(cleanedHud.ContainsKey("evtOnUIMouse1"));
        Assert.False(cleanedHud.ContainsKey("evntHudMoveableSelect"));
        Assert.Equal("[Ctrl][c]", (string?)cleanedHud["evtTogglePlayerStats"]);
    }

    [Theory]
    [InlineData("Accessibility", "ColorGamma", true)]
    [InlineData("Voice", "InputDevice", false)]
    [InlineData("Mobile", "AppRegion", false)]
    [InlineData("General", "WindowMode", false)]
    [InlineData("General", "CfgVersion", false)]
    [InlineData("HUDEvents", "evtOnUIMouse1", false)]
    [InlineData("HUDEvents", "evntHudMoveableSelect", false)]
    [InlineData("Chat", "EnableChatFilter", true)]
    public void Extra_key_filter(string section, string name, bool syncable) =>
        Assert.Equal(syncable, SectionMap.IsSyncableExtra(section, name));
}
