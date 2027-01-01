namespace StashTagger.Core;

public enum TriggerAction { Tag, Scan, Clear, ToggleQuad, OpenFilters, LookUp }

/// <summary>A mouse button or a key, as the hooks report them (virtual key codes cover both).</summary>
public static class InputCodes
{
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

    public (bool Swallow, TriggerAction? Action) Down(int code, bool injected, bool gameForeground, bool shift = false, bool ctrl = false)
    {
        if (injected || !bindings.TryGetValue(code, out var action)) return (false, null);
        if (_held.TryGetValue(code, out var swallowed)) return (swallowed, null);
        _held[code] = gameForeground;
        if (shift && action == TriggerAction.Tag) action = TriggerAction.OpenFilters;
        else if (ctrl && action == TriggerAction.Tag) action = TriggerAction.LookUp;
        return gameForeground ? (true, action) : (false, null);
    }

    /// <summary>True when the release belongs to a press the game never saw.</summary>
    public bool Up(int code, bool injected) => !injected && _held.Remove(code, out var swallowed) && swallowed;
}
