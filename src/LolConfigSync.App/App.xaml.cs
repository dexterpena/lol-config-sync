using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using H.NotifyIcon;
using LolConfigSync.App.Controls;
using LolConfigSync.App.Platform;
using LolConfigSync.App.ViewModels;
using LolConfigSync.Core.Hosting;
using LolConfigSync.Core.Lcu;
using LolConfigSync.Core.Storage;
using Microsoft.Win32;

namespace LolConfigSync.App;

public partial class App : Application, IAppShell
{
    private SingleInstance? _instance;
    private AppHost? _host;
    private AppDataStore _store = null!;
    private TaskbarIcon? _tray;
    private MainWindow? _window;
    private MainViewModel? _vm;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instance = SingleInstance.TryAcquire(() => Dispatcher.BeginInvoke(ShowMainWindow));
        if (_instance is null)
        {
            SingleInstance.SignalExisting();
            Shutdown();
            return;
        }

        if (Environment.ProcessPath is { } runningExe) LolConfigSync.Core.Updates.Updater.CleanupAfterUpdate(runningExe);
        _store = new AppDataStore(AppDataStore.DefaultRoot);
        FileLog.Init(Path.Combine(_store.RootDir, "log.txt"));
        DispatcherUnhandledException += (_, args) =>
        {
            FileLog.Error("Unhandled UI exception", args.Exception);
            ShowError(args.Exception);
            args.Handled = true;
        };

        var settings = _store.LoadSettings();
        if (!AppDataStore.IsSandboxed && Environment.ProcessPath is { } exe)
        {
            try { StartupRegistration.Apply(settings.StartWithWindows, exe); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { FileLog.Error("Startup registration failed", ex); }
        }

        _host = new AppHost(_store, settings.InstallDirOverride, TimeProvider.System, connect: !AppDataStore.IsSandboxed);
        _host.Engine.FirstRunPrompt = (account, cancel) => Dispatcher.InvokeAsync(() => HexDialog.Show(_window,
            "Use this account as your main setup?",
            $"{account.RiotId}'s keybinds, interface, camera and sound settings become the setup every account gets. " +
            "You can change it any time from the editor or pick another account later.",
            "Use as main", "Not this one", cancel)).Task;
        _host.Engine.Notify += message => Dispatcher.BeginInvoke(() => Notify(message));

        _vm = new MainViewModel(_host, _store, Dispatcher, this);
        _window = new MainWindow(_vm);
        _window.StateChanged += (_, _) =>
        {
            if (_window.IsVisible && _window.WindowState == WindowState.Normal) CheckForUpdateOnOpen();
        };
        CreateTray();

        var startInTray = e.Args.Contains("--tray") && _tray is { IsCreated: true };
        if (!startInTray) ShowMainWindow();
        await _host.StartAsync();
        if (startInTray && !AppDataStore.IsSandboxed) await _vm.CheckAutomaticallyAsync(inTray: true);
    }

    public void ChooseLeagueFolder()
    {
        var picker = new OpenFolderDialog { Title = "Choose the League of Legends folder containing LeagueClient.exe" };
        if (picker.ShowDialog(_window) != true) return;
        if (!LeagueInstallLocator.IsLeagueInstall(picker.FolderName))
        {
            ShowMessage("That isn't the League folder", "Choose the League of Legends folder containing LeagueClient.exe.");
            return;
        }
        var settings = _store.LoadSettings();
        settings.InstallDirOverride = picker.FolderName;
        _store.SaveSettings(settings);
        _host?.PreferInstall(picker.FolderName);
    }

    private void CreateTray()
    {
        var menu = new ContextMenu { Style = (Style)FindResource("HexContextMenu") };
        menu.Items.Add(MenuItem("Open LoL Config Sync", ShowMainWindow));
        menu.Items.Add(MenuItem("Sync now", () => _vm?.SyncNowCommand.Execute(null)));
        menu.Items.Add(MenuItem("Quit", Quit));

        _tray = new TaskbarIcon
        {
            IconSource = new BitmapImage(new Uri("pack://application:,,,/Assets/app.ico")),
            ToolTipText = "LoL Config Sync",
            ContextMenu = menu,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(ShowMainWindow),
        };
        UpdateTray();
        if (_host is not null)
        {
            _host.Engine.StatusChanged += _ => Dispatcher.BeginInvoke(() =>
            {
                if (_vm is null) return;
                var text = $"LoL Config Sync\n{_vm.AccountName}\n{_vm.Headline}";
                // WPF caches ToolTipText even when the shell write fails, so retry the native update directly.
                UpdateTray(tray => tray.TrayIcon.UpdateToolTip(text));
            });
        }
    }

    private void UpdateTray(Action<TaskbarIcon>? update = null)
    {
        if (_tray is not { IsDisposed: false } tray) return;

        try
        {
            if (!tray.IsCreated) tray.ForceCreate(enablesEfficiencyMode: false);
            try
            {
                update?.Invoke(tray);
            }
            catch (InvalidOperationException) when (!tray.IsDisposed)
            {
                // Explorer can lose the icon while H.NotifyIcon still reports it as created.
                tray.TrayIcon.TryRemove();
                tray.ForceCreate(enablesEfficiencyMode: false);
                update?.Invoke(tray);
            }
        }
        catch (InvalidOperationException ex)
        {
            FileLog.Error("Windows tray unavailable", ex);
        }
    }

    private MenuItem MenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header, Style = (Style)FindResource("HexMenuItem") };
        item.Click += (_, _) => action();
        return item;
    }

    public void Notify(string message)
    {
        if (_tray is null || !_store.LoadSettings().ShowNotifications) return;
        UpdateTray(tray => tray.ShowNotification("LoL Config Sync", message));
    }

    private void ShowMainWindow()
    {
        if (_window is null) return;
        _vm?.Refresh();
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        else CheckForUpdateOnOpen();
        _window.Activate();
    }

    private void CheckForUpdateOnOpen()
    {
        if (!AppDataStore.IsSandboxed && _vm is not null) _ = _vm.CheckAutomaticallyAsync();
    }

    private async void Quit()
    {
        if (_window is not null)
        {
            _window.HideOnClose = false;
            _window.Close();
        }
        var tray = _tray;
        _tray = null;
        tray?.Dispose();
        if (_host is not null) await _host.DisposeAsync();
        _instance?.Dispose();
        Shutdown();
    }

    // ---- IAppShell ----

    public bool Confirm(string title, string message, string primary, string secondary) =>
        HexDialog.Show(_window, title, message, primary, secondary);

    public void ShowMessage(string title, string message) => HexDialog.Show(_window, title, message);

    public void ExitForUpdate() => Quit();

    public void ShowError(Exception e)
    {
        var message = e is InvalidOperationException ? e.Message : $"{e.Message}\n\nDetails are in {Path.Combine(_store.RootDir, "log.txt")}.";
        HexDialog.Show(_window, "That didn't work", message);
    }

    public void ShowEditor()
    {
        var main = _store.LoadMainSetup();
        if (main is null || _host is null) return;
        var overrides = _store.LoadOverrides();
        var current = _host.Engine.Status.Account;
        var editor = new EditorWindow(close => new EditorViewModel(main, _store.LoadSettings(), overrides,
            KnownAccounts(overrides), current?.Puuid, _host.Engine, close, ShowError));
        ShowChild(editor);
    }

    /// <summary>Every account the app has seen: the logged-in one, accounts with backups, and accounts with own values.</summary>
    private List<(string Puuid, string RiotId)> KnownAccounts(LolConfigSync.Core.Model.AccountOverrides overrides)
    {
        var accounts = new Dictionary<string, string>();
        foreach (var backup in _store.ListBackups().Where(b => !string.IsNullOrEmpty(b.Puuid)).OrderBy(b => b.CreatedAt))
        {
            accounts[backup.Puuid] = string.IsNullOrEmpty(backup.RiotId) ? backup.Puuid : backup.RiotId;
        }
        foreach (var (puuid, account) in overrides.Accounts)
        {
            if (!accounts.ContainsKey(puuid)) accounts[puuid] = string.IsNullOrEmpty(account.RiotId) ? puuid : account.RiotId;
        }
        if (_host?.Engine.Status.Account is { } current) accounts[current.Puuid] = current.RiotId;
        return accounts.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    public void ShowBackups() => OpenBackups(null);

    /// <summary>Opens Backups showing only one account's backups.</summary>
    public void ShowBackupsFor(string puuid) => OpenBackups(puuid);

    private void OpenBackups(string? puuid)
    {
        if (_host is null) return;
        var backups = new BackupsWindow(close => new BackupsViewModel(_store, _host.Engine,
            (title, message) => HexDialog.Show(Windows.OfType<BackupsWindow>().FirstOrDefault(), title, message, "Restore", "Cancel"),
            ShowError, close, puuid));
        ShowChild(backups);
    }

    public IReadOnlyCollection<LolConfigSync.Core.Sync.DiffItem>? ShowReviewChanges(LolConfigSync.Core.Sync.MainUpdatePreview preview)
    {
        var review = new ReviewChangesWindow(preview);
        ShowChild(review);
        return review.Picked;
    }

    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private void ShowChild(Window child)
    {
        if (_window is { IsVisible: true })
        {
            child.Owner = _window;
        }
        else
        {
            child.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        child.ShowDialog();
        _vm?.Refresh();
    }
}
