using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Input;
using LolConfigSync.Core.Presentation;
using LolConfigSync.Core.Storage;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.App.ViewModels;

public sealed class BackupItem(BackupEntry entry)
{
    public BackupEntry Entry { get; } = entry;
    public string RiotId => string.IsNullOrEmpty(Entry.RiotId) ? "Unknown account" : Entry.RiotId;
    public string When => Entry.IsOriginal
        ? $"Original settings ({Entry.CreatedAt.ToLocalTime():MMM d})"
        : Entry.CreatedAt.ToLocalTime().ToString("MMM d, h:mm tt");
    public string Ago => StatusText.Ago(DateTimeOffset.Now - Entry.CreatedAt);
}

public sealed class BackupsViewModel : ObservableObject
{
    private readonly SyncEngine _engine;
    private BackupItem? _selected;
    private string _message = "";

    /// <param name="puuid">When given, only that account's backups are listed and the window is named after it.</param>
    public BackupsViewModel(AppDataStore store, SyncEngine engine, Func<string, string, bool> confirm, Action<Exception> onError, Action close,
        string? puuid = null)
    {
        _engine = engine;
        var entries = store.ListBackups().AsEnumerable();
        if (puuid is not null) entries = entries.Where(b => b.Puuid == puuid);
        var items = entries.Select(b => new BackupItem(b)).ToList();
        Items = CollectionViewSource.GetDefaultView(items);
        Items.GroupDescriptions.Add(new PropertyGroupDescription(nameof(BackupItem.RiotId)));
        IsEmpty = items.Count == 0;

        if (puuid is null)
        {
            Heading = "Backups";
            EmptyText = "No backups yet. An account is backed up automatically the first time your setup syncs to it.";
        }
        else
        {
            var riotId = items.FirstOrDefault()?.Entry.RiotId;
            if (string.IsNullOrEmpty(riotId)) riotId = store.LoadAccounts().Accounts.GetValueOrDefault(puuid)?.RiotId;
            var name = string.IsNullOrEmpty(riotId) ? "this account" : riotId;
            Heading = $"Backups for {name}";
            EmptyText = $"No backups for {name} yet. An account is backed up automatically the first time your setup syncs to it.";
        }

        RestoreCommand = new RelayCommand(async () =>
        {
            var item = _selected!;
            if (!confirm($"Restore {item.RiotId}?",
                    $"This puts back {item.RiotId}'s settings from {item.When}, replacing what the account has now. " +
                    "Your main setup stays the same. The account will show as Not synced and keep these settings until you press Sync to main."))
            {
                return;
            }
            var result = await _engine.RestoreBackupAsync(item.Entry.Path, CancellationToken.None);
            if (result.Warnings.Count > 0)
            {
                Message = string.Join(Environment.NewLine, result.Warnings);
                return;
            }
            Message = $"Restored {item.RiotId} to {item.When}. It now shows as Not synced and keeps these settings until you press Sync to main.";
        }, () => CanRestore, onError);
        CloseCommand = new RelayCommand(close);
    }

    public ICollectionView Items { get; }
    public bool IsEmpty { get; }

    /// <summary>The window title and heading: "Backups", or "Backups for {Riot ID}" when filtered to one account.</summary>
    public string Heading { get; }

    public string EmptyText { get; }
    public ICommand RestoreCommand { get; }
    public ICommand CloseCommand { get; }

    public BackupItem? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            Message = "";
            Raise(nameof(Hint));
        }
    }

    public string Message
    {
        get => _message;
        private set
        {
            if (Set(ref _message, value)) Raise(nameof(HasMessage));
        }
    }

    public bool HasMessage => _message.Length > 0;

    private bool CanRestore => _selected is not null && _selected.Entry.Puuid == _engine.Status.Account?.Puuid;

    public string Hint => _selected switch
    {
        null => "Pick a backup to restore it.",
        _ when CanRestore => $"Restoring replaces {_selected.RiotId}'s current settings.",
        _ => $"Log into {_selected.RiotId} to restore this backup.",
    };
}
