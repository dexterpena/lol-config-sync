using System.Text;
using System.Text.Json.Nodes;
using ZstdSharp;

namespace LolConfigSync.Core.Files;

internal static class InstalledHotkeyDefaults
{
    // WAD v3 indexes each asset by the hash of its path. This entry is the shipped default input INI.
    private const ulong InputAsset = 0xedc2038c3cd43b28;
    private const int TableOffset = 272, EntrySize = 32, MaxIniBytes = 1024 * 1024;

    internal static JsonObject Read(string? configDir)
    {
        if (configDir is null) return [];
        var archive = Path.Combine(configDir, "..", "Game", "DATA", "FINAL", "DATA.wad.client");
        try
        {
            using var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new BinaryReader(file);
            if (file.Length < TableOffset || reader.ReadUInt16() != 0x5752 || reader.ReadByte() != 3) return [];
            file.Position = TableOffset - sizeof(int);
            int count = reader.ReadInt32();
            if (count <= 0 || count > (file.Length - TableOffset) / EntrySize) return [];
            int low = 0, high = count - 1;
            while (low <= high)
            {
                var mid = low + (high - low) / 2;
                file.Position = TableOffset + (long)mid * EntrySize;
                var hash = reader.ReadUInt64();
                if (hash < InputAsset) low = mid + 1;
                else if (hash > InputAsset) high = mid - 1;
                else return ReadEntry(reader);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ZstdException)
        {
            // A missing or patching archive must not prevent reading the player's saved bindings.
        }
        return [];
    }

    private static JsonObject ReadEntry(BinaryReader reader)
    {
        var offset = reader.ReadUInt32();
        var compressed = reader.ReadInt32();
        var size = reader.ReadInt32();
        var format = reader.ReadByte() & 15;
        if (compressed is <= 0 or > MaxIniBytes || size is <= 0 or > MaxIniBytes ||
            (long)offset + compressed > reader.BaseStream.Length) return [];
        reader.BaseStream.Position = offset;
        var bytes = reader.ReadBytes(compressed);
        if (format == 3)
        {
            using var decoder = new Decompressor();
            var decoded = new byte[size];
            if (decoder.Unwrap(bytes, decoded) != size) return [];
            bytes = decoded;
        }
        else if (format != 0 || bytes.Length != size) return [];
        var ini = GameCfgFile.ReadAll(Encoding.UTF8.GetString(bytes).Split('\n'));
        var result = new JsonObject();
        foreach (var section in new[] { "PracticeToolEvents", "ShopEvents", "GameEvents" })
        {
            if (ini[section] is not JsonObject values) continue;
            var kept = new JsonObject();
            foreach (var (key, value) in values)
            {
                // GameEvents also contains developer controls unrelated to player preferences.
                if (section != "GameEvents" || IsPlayerBinding(key)) kept[key] = value?.DeepClone();
            }
            if (kept.Count > 0) result[section] = kept;
        }
        return result;
    }

    private static bool IsPlayerBinding(string key) =>
        key.StartsWith("evtTFT", StringComparison.Ordinal) || key.Contains("Replay", StringComparison.Ordinal) ||
        key.StartsWith("evtChampionSpecificInteraction", StringComparison.Ordinal) ||
        key is "evtOpenChat" or "evtOpenChatAll" or "evtPlayerSelectClick" or "evtPlayerSelectHoldClick" or
            "evtPlayerReleaseMoveClick" or "evtJumpBack" or "evtJumpForward" or "evtEnableDirectedCamera" or
            "evtDisableDirectedCamera" or "evtToggleFogOfWar" or "evtToggleScoreboardGoldDisplay" or "evtShowHideTeamfightUI";
}
