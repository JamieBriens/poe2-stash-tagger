namespace StashTagger.Core;

public enum TriggerAction { Tag, TagAndPrice, Scan, Clear, ToggleQuad, OpenFilters, LookUp }

/// <summary>A mouse button or a key, as the hooks report them (virtual key codes cover both).</summary>
public static class InputCodes
{
    /// <summary>Whether a key may walk, roll, use a skill or close something. Not the ones held with others, nor those for sound and screenshots.</summary>
    public static bool MayLeave(int code) => (Keys)code is not (Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey or Keys.ControlKey or Keys.LControlKey or Keys.RControlKey
        or Keys.Menu or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin or Keys.PrintScreen or Keys.CapsLock or Keys.NumLock or Keys.Scroll
        or (>= Keys.VolumeMute and <= Keys.MediaPlayPause));

    public static int Parse(string name) =>
        name.Trim().ToLowerInvariant() switch
        {
            "middle" => (int)Keys.MButton,
            _ => Enum.TryParse<Keys>(name.Trim(), true, out var key) && key != Keys.None
                ? (int)key
                : throw new FormatException($"Unknown key \"{name}\""),
        };
}

/// <summary>
/// Decides, per physical press, whether to act and whether the game may see it. One action per press:
/// repeats are ignored until the button is released.
/// </summary>
public sealed class TriggerState(IReadOnlyDictionary<int, TriggerAction> bindings)
{
    private readonly Dictionary<int, bool> _held = []; // code -> was the press swallowed

    public (bool Swallow, TriggerAction? Action) Down(int code, bool injected, bool gameForeground, bool shift = false, bool ctrl = false, bool alt = false)
    {
        if (injected || !bindings.TryGetValue(code, out var action)) return (false, null);
        if (_held.TryGetValue(code, out var swallowed)) return (swallowed, null);
        _held[code] = gameForeground;
        if (shift && action == TriggerAction.Tag) action = TriggerAction.OpenFilters;
        else if (ctrl && action == TriggerAction.Tag) action = TriggerAction.LookUp;
        else if (alt && action == TriggerAction.Tag) action = TriggerAction.TagAndPrice;
        return gameForeground ? (true, action) : (false, null);
    }

    /// <summary>A left click with these held on an item opens the game's own market for it: Ctrl + Shift, or Shift + Alt for its price check.</summary>
    public static bool OpensMarket(bool shift, bool ctrl, bool alt) => shift && (ctrl || alt);

    /// <summary>True when the release belongs to a press the game never saw.</summary>
    public bool Up(int code, bool injected) => !injected && _held.Remove(code, out var swallowed) && swallowed;
}
