using LolConfigSync.App.Controls;
using LolConfigSync.App.ViewModels;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.App;

public partial class ReviewChangesWindow : HexWindow
{
    public ReviewChangesWindow(MainUpdatePreview preview)
    {
        InitializeComponent();
        DataContext = new ReviewChangesViewModel(preview, picked =>
        {
            Picked = picked;
            Close();
        });
    }

    /// <summary>The differences the user chose to copy into main, or null if they cancelled.</summary>
    public IReadOnlyCollection<DiffItem>? Picked { get; private set; }
}
