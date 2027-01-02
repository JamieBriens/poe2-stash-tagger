using System.Text.Json;

namespace StashTagger.Core;

public sealed class Settings
{
    public string TagKey { get; set; } = "XButton1";
    public string ClearKey { get; set; } = "F8";
    public string ToggleQuadKey { get; set; } = "F9";
    /// <summary>The game's own key for the inventory; empty to leave it alone.</summary>
    public string InventoryKey { get; set; } = "I";
    public string CopyChord { get; set; } = "Ctrl+C";
    public string[] CloseKeys { get; set; } = ["Escape", "Space", "Left", "Right"];
    public bool ScanWithFirstItem { get; set; }
    public int StatusMs { get; set; } = 3000;
    public int CopyTimeoutMs { get; set; } = 1000;
    public int StashOffsetX { get; set; }
    public int StashOffsetY { get; set; }
    public int InventoryOffsetX { get; set; }
    public int InventoryOffsetY { get; set; }

    public DetectionOptions Detection(StashMode mode) =>
        new(mode, new Point(StashOffsetX, StashOffsetY), new Point(InventoryOffsetX, InventoryOffsetY));

    public static Settings Parse(string json) => JsonSerializer.Deserialize<Settings>(json, JsonFiles.Options) ?? new Settings();
}
