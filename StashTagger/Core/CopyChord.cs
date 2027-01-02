namespace StashTagger.Core;

public readonly record struct KeyStroke(Keys Key, bool Down);

/// <summary>Builds the key events for the copy chord around whatever the user is physically holding.</summary>
public static class CopyChord
{
    public static (Keys[] Modifiers, Keys Key) Parse(string chord)
    {
        var parts = chord.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) throw new FormatException("Empty copy chord");
        var modifiers = parts[..^1].Select(p => p.ToLowerInvariant() switch
        {
            "ctrl" => Keys.ControlKey,
            "alt" => Keys.Menu,
            "shift" => Keys.ShiftKey,
            _ => throw new FormatException($"Unknown modifier \"{p}\""),
        }).ToArray();
        return (modifiers, (Keys)InputCodes.Parse(parts[^1]));
    }

    /// <summary>
    /// A held chord modifier is left to the user (no press, no release of ours). A held modifier that
    /// isn't part of the chord is released and not pressed again, so nothing can end up stuck down. That goes for Alt too: it pins
    /// the game's popups, and with more than one of them up the game may copy nothing. It is let go with Ctrl already down, as
    /// Alt by itself would open a window's menu.
    /// </summary>
    public static IReadOnlyList<KeyStroke> Build(string chord, Func<Keys, bool> held)
    {
        var (modifiers, key) = Parse(chord);
        var strokes = new List<KeyStroke>();
        foreach (var other in new[] { Keys.ShiftKey, Keys.ControlKey, Keys.LWin, Keys.RWin })
            if (!modifiers.Contains(other) && held(other)) strokes.Add(new(other, false));
        var ours = modifiers.Where(m => !held(m)).ToList();
        strokes.AddRange(ours.Select(m => new KeyStroke(m, true)));
        if (!modifiers.Contains(Keys.Menu) && held(Keys.Menu)) strokes.Add(new(Keys.Menu, false));
        strokes.Add(new(key, true));
        strokes.Add(new(key, false));
        strokes.AddRange(Enumerable.Reverse(ours).Select(m => new KeyStroke(m, false)));
        return strokes;
    }
}
