using System.Text;
using System.Text.RegularExpressions;

namespace StashTagger.Core;

/// <summary>
/// Whether the player is in a town or hideout, from the area names the game writes to its own log file.
/// Only those lines are looked at, nothing of the log is kept, and it is only read when asked.
/// </summary>
public sealed class GameLog
{
    private const int FarthestBack = 8 << 20;
    private static readonly Regex Area = new("""Generating level \d+ area "([^"]+)""", RegexOptions.CultureInvariant);

    private string? _file, _area;
    private long _read;

    public static bool IsTown(string? area) =>
        area != null && (area.StartsWith("Hideout", StringComparison.OrdinalIgnoreCase) || area.EndsWith("_town", StringComparison.OrdinalIgnoreCase) || area.EndsWith("_Hub", StringComparison.OrdinalIgnoreCase));

    /// <summary>False when it can't be told.</summary>
    public bool InTown(string? file)
    {
        if (file == null) return false;
        try
        {
            using var log = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file != _file || log.Length < _read) (_file, _area, _read) = (file, null, Math.Max(0, log.Length - FarthestBack));
            log.Position = _read;
            var bytes = new byte[Math.Min(log.Length - _read, FarthestBack)];
            var got = log.ReadAtLeast(bytes, bytes.Length, false);
            var whole = Array.LastIndexOf(bytes, (byte)'\n', got - 1 < 0 ? 0 : got - 1, got) + 1; // the last line may still be being written
            _read += whole;
            // A player can type anything in the chat, but not at the start of what the game itself logs.
            foreach (var line in Encoding.UTF8.GetString(bytes, 0, whole).Split('\n'))
                if (line.Contains("[DEBUG Client", StringComparison.Ordinal) && line.IndexOf("] Generating level", StringComparison.Ordinal) is > 0 and var at
                    && line.IndexOf(']') == at && Area.Match(line, at) is { Success: true } m) _area = m.Groups[1].Value;
            return IsTown(_area);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
