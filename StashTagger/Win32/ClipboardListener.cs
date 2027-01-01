using System.Runtime.InteropServices;
using StashTagger.Core;

namespace StashTagger.Win32;

/// <summary>Receives the clipboard-changed notification; reads only when asked to.</summary>
internal sealed class ClipboardListener : NativeWindow, IClipboardSource, IDisposable
{
    public event Action? Changed;

    public ClipboardListener()
    {
        CreateHandle(new CreateParams());
        Native.AddClipboardFormatListener(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_CLIPBOARDUPDATE) Changed?.Invoke();
        base.WndProc(ref m);
    }

    public string? ReadText()
    {
        // The writer may still hold the clipboard; retry opening it, but read only once.
        var open = false;
        for (var attempt = 0; !open && attempt < 10; attempt++)
        {
            open = Native.OpenClipboard(Handle);
            if (!open) Thread.Sleep(5);
        }
        if (!open) return null;
        try
        {
            var memory = Native.GetClipboardData(Native.CF_UNICODETEXT);
            if (memory == IntPtr.Zero) return null;
            var pointer = Native.GlobalLock(memory);
            if (pointer == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(pointer); }
            finally { Native.GlobalUnlock(memory); }
        }
        finally { Native.CloseClipboard(); }
    }

    public void Dispose()
    {
        Native.RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }
}
