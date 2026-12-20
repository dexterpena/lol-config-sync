using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LolConfigSync.Core.Lcu;

/// <summary>Finds the League of Legends install directory (where <c>lockfile</c> and <c>Config\</c> live).</summary>
public static class LeagueInstallLocator
{
    public const string DefaultInstallDir = @"C:\Riot Games\League of Legends";

    public static string? Locate(string? riotClientInstallsJson, string? runningClientExePath, Func<string, bool> isLeagueInstall) =>
        FindInstalls(riotClientInstallsJson, runningClientExePath is null ? [] : [runningClientExePath], null, isLeagueInstall)
            .FirstOrDefault();

    public static string? LocateOnThisMachine() => FindInstalls(null).FirstOrDefault();

    /// <summary>Re-evaluate while disconnected. A saved folder may still exist after a move or a second install.</summary>
    internal static IEnumerable<string> FindInstalls(string? preferredDir) =>
        FindInstalls(ReadInstallsJson(), RunningClientPaths(), preferredDir, IsLeagueInstall);

    internal static IEnumerable<string> FindInstalls(string? installsJson, IEnumerable<string> runningPaths,
        string? preferredDir, Func<string, bool> isLeagueInstall)
    {
        var candidates = runningPaths.Select(Path.GetDirectoryName).OfType<string>();
        if (!string.IsNullOrWhiteSpace(preferredDir)) candidates = candidates.Append(preferredDir);
        return candidates.Concat(FromInstallsJson(installsJson)).Append(DefaultInstallDir)
            .Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).Where(isLeagueInstall);
    }

    private static string? ReadInstallsJson()
    {
        string? installsJson = null;
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "RiotClientInstalls.json");
            if (File.Exists(path)) installsJson = File.ReadAllText(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return installsJson;
    }

    public static bool IsLeagueInstall(string dir) =>
        Path.IsPathFullyQualified(dir) && File.Exists(Path.Combine(dir, "LeagueClient.exe"));

    private static IEnumerable<string> FromInstallsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["associated_client"] is not JsonObject clients) return [];
            return clients
                .Select(kv => kv.Key)
                .OrderByDescending(k => k.Contains("League of Legends", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Normalize(string path) =>
        path.Replace('/', Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar);

    private static List<string> RunningClientPaths()
    {
        var paths = new List<string>();
        foreach (var name in new[] { "LeagueClientUx", "LeagueClient" })
        {
            Process[] clients;
            try { clients = Process.GetProcessesByName(name); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { continue; }

            foreach (var client in clients)
            {
                using (client)
                {
                    try
                    {
                        if (client.MainModule?.FileName is { } path) paths.Add(path);
                    }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException
                        or UnauthorizedAccessException or NotSupportedException)
                    {
                        // Elevated or exiting client. Still try the other processes and Riot's metadata.
                    }
                }
            }
        }
        return paths;
    }
}
