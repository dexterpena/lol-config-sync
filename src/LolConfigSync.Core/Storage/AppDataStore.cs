using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LolConfigSync.Core.Model;

namespace LolConfigSync.Core.Storage;

/// <summary>One saved backup. <see cref="IsOriginal"/> marks the account's settings from before its first sync, which is never pruned.</summary>
public sealed record BackupEntry(string Puuid, string RiotId, DateTimeOffset CreatedAt, string Path, bool IsOriginal = false);

/// <summary>Persists the main setup, app settings and per-account backups under one root directory.</summary>
public sealed class AppDataStore(string rootDir)
{
    public const int BackupsPerAccount = 10;
    private const string BackupTimeFormat = "yyyyMMdd-HHmmss-fff";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private const string OriginalBackupName = "original.json";

    /// <summary>
    /// Environment variable that redirects all app data to a sandbox folder. A sandboxed run never
    /// connects to the League client and never touches the registry or League's files.
    /// </summary>
    public const string DataDirVariable = "LOLCONFIGSYNC_DATA_DIR";

    /// <summary>Folder next to the program that holds its data, so a portable copy carries its setup with it.</summary>
    public const string PortableFolderName = "data";

    /// <summary>
    /// Where data lives: the sandbox override if set, else a <c>data</c> folder next to the program,
    /// else (when the program folder isn't writable, e.g. Program Files) <c>%APPDATA%\LolConfigSync</c>.
    /// </summary>
    public static string DefaultRoot =>
        ResolveRoot(Environment.GetEnvironmentVariable(DataDirVariable), AppContext.BaseDirectory, CanWriteTo);

    public static bool IsSandboxed => IsSandbox(Environment.GetEnvironmentVariable(DataDirVariable));

    public static bool IsSandbox(string? overrideDir) => !string.IsNullOrWhiteSpace(overrideDir);

    public static string ResolveRoot(string? overrideDir, string appDir, Func<string, bool> canWriteTo)
    {
        if (!string.IsNullOrWhiteSpace(overrideDir)) return overrideDir;
        var portable = System.IO.Path.Combine(appDir, PortableFolderName);
        return canWriteTo(portable)
            ? portable
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LolConfigSync");
    }

    /// <summary>True when <paramref name="dir"/> exists (or can be created) and a file can be written there.</summary>
    public static bool CanWriteTo(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = System.IO.Path.Combine(dir, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public string RootDir { get; } = rootDir;
    private string MainSetupPath => System.IO.Path.Combine(RootDir, "main-setup.json");
    private string PreviousMainSetupPath => System.IO.Path.Combine(RootDir, "main-setup.prev.json");
    private string SettingsPath => System.IO.Path.Combine(RootDir, "settings.json");
    private string OverridesPath => System.IO.Path.Combine(RootDir, "account-settings.json");
    private string AccountsPath => System.IO.Path.Combine(RootDir, "accounts.json");
    private string BackupsDir => System.IO.Path.Combine(RootDir, "backups");

    public SetupSnapshot? LoadMainSetup() => TryRead<SetupSnapshot>(MainSetupPath);

    /// <summary>The main setup as it was before the most recent save (a one-step undo).</summary>
    public SetupSnapshot? LoadPreviousMainSetup() => TryRead<SetupSnapshot>(PreviousMainSetupPath);

    public void SaveMainSetup(SetupSnapshot snapshot)
    {
        if (File.Exists(MainSetupPath)) File.Copy(MainSetupPath, PreviousMainSetupPath, overwrite: true);
        WriteAtomic(MainSetupPath, snapshot);
    }

    /// <summary>Per-account settings (each account's own values).</summary>
    public AccountOverrides LoadOverrides() => TryRead<AccountOverrides>(OverridesPath) ?? new AccountOverrides();

    public void SaveOverrides(AccountOverrides overrides) => WriteAtomic(OverridesPath, overrides);

    /// <summary>Every account the app has seen, with its sync state.</summary>
    public AccountRegistry LoadAccounts() => TryRead<AccountRegistry>(AccountsPath) ?? new AccountRegistry();

    public void SaveAccounts(AccountRegistry registry) => WriteAtomic(AccountsPath, registry);

    /// <summary>
    /// The registry merged with accounts that only appear in backups (state <see cref="AccountSyncState.NeverSynced"/>,
    /// last seen when their newest backup was made).
    /// </summary>
    public IReadOnlyList<(string Puuid, KnownAccount Account)> KnownAccounts()
    {
        var registry = LoadAccounts();
        var result = registry.Accounts.Select(a => (a.Key, a.Value)).ToList();
        foreach (var newest in ListBackups().Where(b => !registry.Accounts.ContainsKey(b.Puuid)).GroupBy(b => b.Puuid))
        {
            var latest = newest.MaxBy(b => b.CreatedAt)!;
            result.Add((newest.Key, new KnownAccount { RiotId = latest.RiotId, LastSeen = latest.CreatedAt }));
        }
        return result;
    }

    /// <summary>Migration: with no main account chosen yet, the account the main setup was captured from becomes main.</summary>
    public void EnsureMainAccount()
    {
        var settings = LoadSettings();
        if (!string.IsNullOrEmpty(settings.MainAccountPuuid)) return;
        if (LoadMainSetup() is not { CapturedFromPuuid.Length: > 0 } setup) return;
        SetMainAccount(setup.CapturedFromPuuid, setup.CapturedFromRiotId);
    }

    public AppSettings LoadSettings() => TryRead<AppSettings>(SettingsPath) ?? new AppSettings();

    /// <summary>
    /// Saves app settings. The main account identity is owned by the engine: the stored
    /// <see cref="AppSettings.MainAccountPuuid"/> and <see cref="AppSettings.MainAccountRiotId"/> are kept,
    /// whatever the caller passed, so a stale copy can never change or clear main (the caller's copy is refreshed
    /// with the stored identity). Use <see cref="SetMainAccount"/> to change main.
    /// </summary>
    public void SaveSettings(AppSettings settings)
    {
        var stored = LoadSettings();
        settings.MainAccountPuuid = stored.MainAccountPuuid;
        settings.MainAccountRiotId = stored.MainAccountRiotId;
        WriteAtomic(SettingsPath, settings);
    }

    /// <summary>Makes <paramref name="puuid"/> the main account (the only way main's identity changes).</summary>
    public void SetMainAccount(string puuid, string? riotId)
    {
        var settings = LoadSettings();
        settings.MainAccountPuuid = puuid;
        settings.MainAccountRiotId = riotId;
        WriteAtomic(SettingsPath, settings);
    }

    /// <summary>
    /// Saves a backup named after <see cref="SetupSnapshot.CapturedAt"/> and prunes old ones for that account.
    /// The account's very first backup is also pinned as its original and is never pruned.
    /// </summary>
    public string SaveBackup(SetupSnapshot snapshot, IReadOnlySet<SnapshotPart>? unreadable = null)
    {
        var dir = System.IO.Path.Combine(BackupsDir, BackupFolderName(snapshot));
        var original = System.IO.Path.Combine(dir, OriginalBackupName);
        snapshot.UnreadableParts = unreadable is null ? [] : [.. unreadable];
        if (!File.Exists(original))
        {
            WriteAtomic(original, snapshot);
        }
        else
        {
            var first = LoadBackup(original);
            if (first.CapturedFromPuuid != snapshot.CapturedFromPuuid)
                throw new IOException("The original backup in this folder belongs to a different account.");
            if (first.UnreadableParts is { Count: > 0 } missing)
            {
                var recovered = missing.Except(snapshot.UnreadableParts).ToArray();
                if (recovered.Length > 0)
                {
                    first.CopyPartsFrom(snapshot, recovered);
                    missing.ExceptWith(recovered);
                    WriteAtomic(original, first);
                }
            }
        }

        var name = snapshot.CapturedAt.UtcDateTime.ToString(BackupTimeFormat, CultureInfo.InvariantCulture);
        var path = System.IO.Path.Combine(dir, name + ".json");
        WriteAtomic(path, snapshot);

        var rotating = Directory.GetFiles(dir, "*.json")
            .Where(f => !string.Equals(System.IO.Path.GetFileName(f), OriginalBackupName, StringComparison.OrdinalIgnoreCase));
        foreach (var old in rotating.OrderDescending(StringComparer.Ordinal).Skip(BackupsPerAccount))
        {
            File.Delete(old);
        }
        return path;
    }

    public IReadOnlyList<BackupEntry> ListBackups()
    {
        if (!Directory.Exists(BackupsDir)) return [];
        var entries = new List<BackupEntry>();
        foreach (var file in Directory.EnumerateFiles(BackupsDir, "*.json", SearchOption.AllDirectories))
        {
            if (string.Equals(System.IO.Path.GetFileName(file), OriginalBackupName, StringComparison.OrdinalIgnoreCase))
            {
                if (TryRead<SetupSnapshot>(file) is { } first)
                {
                    entries.Add(new BackupEntry(first.CapturedFromPuuid, first.CapturedFromRiotId, first.CapturedAt, file, IsOriginal: true));
                }
                continue;
            }
            if (!DateTime.TryParseExact(System.IO.Path.GetFileNameWithoutExtension(file), BackupTimeFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var created))
            {
                continue;
            }
            var snapshot = TryRead<SetupSnapshot>(file);
            if (snapshot is null) continue;
            entries.Add(new BackupEntry(snapshot.CapturedFromPuuid, snapshot.CapturedFromRiotId,
                new DateTimeOffset(created, TimeSpan.Zero), file));
        }
        return entries.OrderByDescending(e => e.CreatedAt).ToList();
    }

    public SetupSnapshot LoadBackup(string path) =>
        TryRead<SetupSnapshot>(path) ?? throw new InvalidDataException($"Backup is missing or unreadable: {path}");

    private static T? TryRead<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Backups are filed under the account's nickname (Riot ID); the account id is the fallback.</summary>
    private static string BackupFolderName(SetupSnapshot snapshot) =>
        SafeName(string.IsNullOrWhiteSpace(snapshot.CapturedFromRiotId) ? snapshot.CapturedFromPuuid : snapshot.CapturedFromRiotId.Trim());

    private static string SafeName(string text)
    {
        var name = string.Concat(text.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return name.Length == 0 ? "unknown" : name;
    }
}
