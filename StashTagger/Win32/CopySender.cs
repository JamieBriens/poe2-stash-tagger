using System.Runtime.InteropServices;
using StashTagger.Core;

namespace StashTagger.Win32;

/// <summary>The only thing ever sent to the game: one copy chord.</summary>
internal sealed class CopySender(string chord) : ICopySender
{
    public void SendCopy()
    {
        var inputs = CopyChord.Build(chord, k => (Native.GetAsyncKeyState((int)k) & 0x8000) != 0)
            .Select(s => new Native.Input
            {
                Type = Native.INPUT_KEYBOARD,
                Data = new Native.InputUnion
                {
                    Key = new Native.KeyInput
                    {
                        Vk = (ushort)s.Key,
                        Scan = (ushort)Native.MapVirtualKey((uint)s.Key, 0),
                        Flags = s.Down ? 0 : Native.KEYEVENTF_KEYUP,
                    },
                },
            }).ToArray();
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.Input>());
    }
}
