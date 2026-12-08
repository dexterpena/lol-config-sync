using LolConfigSync.App.ViewModels;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.App.Tests;

public class ReviewChangesViewModelTests
{
    private IReadOnlyCollection<DiffItem>? _result;
    private bool _closed;

    private static DiffItem Hotkey(string label, string? oldText, string? newText) =>
        new(SyncSection.Hotkeys, "Hotkeys", label, oldText, newText, null, null);

    private static readonly DiffItem Q = Hotkey("Ability 1 (Q)", "Q", "A");
    private static readonly DiffItem QuickCast = Hotkey("Quick cast all", "Off", "On");
    private static readonly DiffItem HudScale = new(SyncSection.Interface, "Interface", "HUD scale", "0.75", "0.90", null, null);
    private static readonly DiffItem Runes = new(SyncSection.RunePages, "Rune pages", "Rune pages", null, "\"Jungle\" added", null, SnapshotPart.Runes);

    private ReviewChangesViewModel Vm(params DiffItem[] items) =>
        new(new MainUpdatePreview(new Account("p", "Alt#EUW", 1), new SetupSnapshot(), items, DateTimeOffset.UnixEpoch),
            picked => { _closed = true; _result = picked; });

    [Fact]
    public void Title_count_and_groups_follow_the_preview()
    {
        var vm = Vm(Q, QuickCast, HudScale);
        Assert.Equal("Update main from Alt#EUW", vm.Title);
        Assert.Equal("3 settings will change in your main setup.", vm.Subtitle);
        Assert.Equal(["Hotkeys", "Interface"], vm.Groups.Select(g => g.Name));
        Assert.Equal("(2)", vm.Groups[0].CountText);
        Assert.Equal(3, vm.PickedCount);
        Assert.Equal("_Update main (3)", vm.ApplyText);
    }

    [Fact]
    public void One_setting_is_singular()
    {
        Assert.Equal("1 setting will change in your main setup.", Vm(Q).Subtitle);
    }

    [Fact]
    public void Unticking_a_row_makes_its_group_mixed_and_updates_the_count()
    {
        var vm = Vm(Q, QuickCast, HudScale);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Groups[0].Rows[0].IsChecked = false;

        Assert.Null(vm.Groups[0].IsChecked);
        Assert.Equal(2, vm.PickedCount);
        Assert.Equal("_Update main (2)", vm.ApplyText);
        Assert.Contains(nameof(vm.PickedCount), raised);
        Assert.Contains(nameof(vm.ApplyText), raised);
    }

    [Fact]
    public void Clicking_a_mixed_group_ticks_every_row_then_unticks_them()
    {
        var vm = Vm(Q, QuickCast);
        var group = vm.Groups[0];
        group.Rows[0].IsChecked = false;

        group.IsChecked = false; // WPF cycles a mixed checkbox to false on click
        Assert.True(group.IsChecked);
        Assert.All(group.Rows, r => Assert.True(r.IsChecked));

        group.IsChecked = false;
        Assert.False(group.IsChecked);
        Assert.Equal(0, vm.PickedCount);
    }

    [Fact]
    public void Apply_is_disabled_at_zero_and_returns_only_ticked_items()
    {
        var vm = Vm(Q, QuickCast, HudScale);
        vm.Groups[0].IsChecked = false;
        vm.Groups[1].IsChecked = false;
        Assert.False(vm.ApplyCommand.CanExecute(null));

        vm.Groups[0].Rows[1].IsChecked = true;
        Assert.True(vm.ApplyCommand.CanExecute(null));
        vm.ApplyCommand.Execute(null);

        Assert.True(_closed);
        Assert.Equal([QuickCast], _result);
    }

    [Fact]
    public void Cancel_returns_null()
    {
        var vm = Vm(Q);
        vm.CancelCommand.Execute(null);
        Assert.True(_closed);
        Assert.Null(_result);
    }

    [Fact]
    public void Rows_show_empty_values_and_summaries_readably()
    {
        var vm = Vm(Hotkey("Ping", null, "G"), Runes);
        var ping = vm.Groups[0].Rows[0];
        Assert.Equal("(empty)", ping.OldText);
        Assert.False(ping.IsSummary);
        Assert.Equal("Ping: (empty) to G", ping.AccessibleName);

        var runes = vm.Groups[1].Rows[0];
        Assert.True(runes.IsSummary);
        Assert.Equal("Rune pages: \"Jungle\" added", runes.AccessibleName);
    }
}
