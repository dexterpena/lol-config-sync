using System.IO;
using LolConfigSync.Core.Storage;

namespace LolConfigSync.App.Platform;

/// <summary>Keeps one copy of the app running; a second launch asks the first to show its window.</summary>
public sealed class SingleInstance : IDisposable
{
    // A sandbox run gets names of its own (per data folder) so it can run beside the installed app.
    private static readonly string BaseName = AppDataStore.IsSandboxed
        ? $@"Local\LolConfigSync.Sandbox.{SandboxKey(AppDataStore.DefaultRoot)}"
        : @"Local\LolConfigSync";
    private static readonly string MutexName = BaseName;
    private static readonly string ShowEventName = BaseName + ".Show";

    private static string SandboxKey(string dataDir) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            Path.GetFullPath(dataDir).TrimEnd('\\', '/').ToUpperInvariant())))[..16];

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle showEvent, Action onShowRequested)
    {
        _mutex = mutex;
        _showEvent = showEvent;
        _registration = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Returns null when another instance already owns the app.</summary>
    public static SingleInstance? TryAcquire(Action onShowRequested)
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }
        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        return new SingleInstance(mutex, showEvent, onShowRequested);
    }

    public static void SignalExisting()
    {
        if (EventWaitHandle.TryOpenExisting(ShowEventName, out var handle))
        {
            using (handle) handle.Set();
        }
    }

    public void Dispose()
    {
        _registration.Unregister(null);
        _showEvent.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
