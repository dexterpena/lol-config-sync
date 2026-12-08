using System.ComponentModel;
using System.Windows.Media.Animation;
using LolConfigSync.App.Controls;
using LolConfigSync.App.ViewModels;
using LolConfigSync.Core.Presentation;

namespace LolConfigSync.App;

public partial class MainWindow : HexWindow
{
    private readonly MainViewModel _vm;
    private Storyboard? _pulse;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Tone)) UpdatePulse();
        };
        Loaded += (_, _) => UpdatePulse();
    }

    /// <summary>When true, closing hides to the tray instead of exiting.</summary>
    public bool HideOnClose { get; set; } = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (HideOnClose)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    /// <summary>Opens an account row's ⋯ menu under its button, by click or keyboard.</summary>
    private void OnMoreActionsClick(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { ContextMenu: { } menu } button) return;
        menu.DataContext = button.DataContext;
        menu.PlacementTarget = button;
        // Right-aligned under the button, so the menu stays inside the window.
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, target, _) =>
        [
            new(new System.Windows.Point(target.Width - popup.Width, target.Height),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
        ];
        menu.IsOpen = true;
    }

    private void UpdatePulse()
    {
        _pulse ??= (Storyboard)FindResource("PulseStoryboard");
        if (_vm.Tone == StatusTone.Syncing && _vm.AnimationsEnabled) _pulse.Begin(this, isControllable: true);
        else _pulse.Stop(this);
    }
}
