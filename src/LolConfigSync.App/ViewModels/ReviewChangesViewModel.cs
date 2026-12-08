using System.Windows.Input;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.App.ViewModels;

/// <summary>One difference the user can tick to copy into main.</summary>
public sealed class DiffRowViewModel(DiffItem item, Action onChanged) : ObservableObject
{
    private bool _isChecked = true;

    public DiffItem Item { get; } = item;

    /// <summary>Rune pages, item sets and client settings: one summary line instead of old → new.</summary>
    public bool IsSummary => Item.Part is not null;

    /// <summary>What a screen reader announces for the row.</summary>
    public string AccessibleName => IsSummary
        ? $"{Item.Label}: {Item.NewText}"
        : $"{Item.Label}: {Show(Item.OldText)} to {Show(Item.NewText)}";

    public string OldText => Show(Item.OldText);
    public string NewText => Show(Item.NewText);

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (Set(ref _isChecked, value)) onChanged();
        }
    }

    private static string Show(string? text) => string.IsNullOrEmpty(text) ? "(empty)" : text;
}

/// <summary>A section of differences (Hotkeys, Interface, …) with a tri-state checkbox for all its rows.</summary>
public sealed class DiffGroupViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private bool _updating;

    public DiffGroupViewModel(string name, IEnumerable<DiffItem> items, Action onChanged)
    {
        Name = name;
        _onChanged = onChanged;
        Rows = items.Select(i => new DiffRowViewModel(i, OnRowChanged)).ToList();
    }

    public string Name { get; }
    public IReadOnlyList<DiffRowViewModel> Rows { get; }
    public string CountText => $"({Rows.Count})";

    /// <summary>True when every row is ticked, false when none is, null in between. Setting it sets every row;
    /// clicking a mixed group ticks everything.</summary>
    public bool? IsChecked
    {
        get
        {
            var picked = Rows.Count(r => r.IsChecked);
            return picked == Rows.Count ? true : picked == 0 ? false : null;
        }
        set
        {
            var target = value != false || IsChecked is null;
            _updating = true;
            foreach (var row in Rows) row.IsChecked = target;
            _updating = false;
            OnRowChanged();
        }
    }

    private void OnRowChanged()
    {
        if (_updating) return;
        Raise(nameof(IsChecked));
        _onChanged();
    }
}

/// <summary>The "Review changes" dialog: pick which of an account's differences go into the main setup.</summary>
public sealed class ReviewChangesViewModel : ObservableObject
{
    public ReviewChangesViewModel(MainUpdatePreview preview, Action<IReadOnlyCollection<DiffItem>?> close)
    {
        Title = $"Update main from {preview.Account.RiotId}";
        Subtitle = preview.Items.Count == 1
            ? "1 setting will change in your main setup."
            : $"{preview.Items.Count} settings will change in your main setup.";
        Groups = preview.Items
            .GroupBy(i => i.Group)
            .Select(g => new DiffGroupViewModel(g.Key, g, OnPickedChanged))
            .ToList();
        ApplyCommand = new RelayCommand(() => close(Picked()), () => PickedCount > 0);
        CancelCommand = new RelayCommand(() => close(null));
    }

    public string Title { get; }
    public string Subtitle { get; }
    public IReadOnlyList<DiffGroupViewModel> Groups { get; }

    public int PickedCount => Groups.Sum(g => g.Rows.Count(r => r.IsChecked));
    public string ApplyText => $"_Update main ({PickedCount})";

    public ICommand ApplyCommand { get; }
    public ICommand CancelCommand { get; }

    private List<DiffItem> Picked() => Groups.SelectMany(g => g.Rows).Where(r => r.IsChecked).Select(r => r.Item).ToList();

    private void OnPickedChanged()
    {
        Raise(nameof(PickedCount));
        Raise(nameof(ApplyText));
        CommandManager.InvalidateRequerySuggested();
    }
}
