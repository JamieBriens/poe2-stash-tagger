using System.Runtime.InteropServices;
using StashTagger.Core;

namespace StashTagger.Win32;

/// <summary>Reads the words in a picture with Windows' own text recognition, on this computer. Called directly, as the usual way in would add 25 MB.</summary>
public sealed class WindowsText : ITextReader
{
    public IReadOnlyList<TextLine> Read(PixelImage image, Rectangle area, int enlarge)
    {
        // Away from the window's own thread, which must not wait for Windows' answers.
        try { return Task.Run(() => Recognize(image, area, enlarge)).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException or NotSupportedException or TimeoutException or ArgumentException) { return []; }
    }

    private static IReadOnlyList<TextLine> Recognize(PixelImage image, Rectangle area, int enlarge)
    {
        var (w, h) = (area.Width * enlarge, area.Height * enlarge);
        var bytes = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                // Smoothly between the four pixels around it: blocks are harder to read.
                float fx = Math.Clamp((x + 0.5f) / enlarge - 0.5f, 0, area.Width - 1), fy = Math.Clamp((y + 0.5f) / enlarge - 0.5f, 0, area.Height - 1);
                var (x0, y0) = ((int)fx, (int)fy);
                var (x1, y1) = (Math.Min(x0 + 1, area.Width - 1), Math.Min(y0 + 1, area.Height - 1));
                var (a, b, c, d) = (image.Rgb(area.X + x0, area.Y + y0), image.Rgb(area.X + x1, area.Y + y0), image.Rgb(area.X + x0, area.Y + y1), image.Rgb(area.X + x1, area.Y + y1));
                byte Mix(int p, int q, int r, int s) => (byte)((p * (1 - (fx - x0)) + q * (fx - x0)) * (1 - (fy - y0)) + (r * (1 - (fx - x0)) + s * (fx - x0)) * (fy - y0) + 0.5f);
                var i = (y * w + x) * 4;
                (bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]) = (Mix(a.B, b.B, c.B, d.B), Mix(a.G, b.G, c.G, d.G), Mix(a.R, b.R, c.R, d.R), 255);
            }

        var engines = Factory<IOcrEngineStatics>("Windows.Media.Ocr.OcrEngine");
        // The game's names are English here, whatever language Windows is in.
        var engine = English(engines) ?? engines.FromUserLanguages();
        if (engine == null || Math.Max(w, h) > engines.MaxImageDimension()) return [];
        var buffer = Factory<ICryptographicBufferStatics>("Windows.Security.Cryptography.CryptographicBuffer").CreateFromByteArray((uint)bytes.Length, bytes);
        var bitmap = Factory<ISoftwareBitmapStatics>("Windows.Graphics.Imaging.SoftwareBitmap").CreateCopyFromBuffer(buffer, 87 /* Bgra8 */, w, h);
        var work = engine.RecognizeAsync(bitmap);
        var info = (IAsyncInfo)work;
        for (var i = 0; info.Status() == 0; i++)
        {
            if (i > 1500) throw new TimeoutException();
            Thread.Sleep(2);
        }
        if (info.Status() != 1) return [];
        var lines = work.GetResults().Lines();
        var found = new List<TextLine>();
        for (uint i = 0; i < lines.Size(); i++)
        {
            var line = lines.GetAt(i);
            var words = line.Words();
            RectangleF? box = null;
            for (uint j = 0; j < words.Size(); j++)
            {
                var r = words.GetAt(j).BoundingRect();
                var at = new RectangleF(area.X + r.X / enlarge, area.Y + r.Y / enlarge, r.Width / enlarge, r.Height / enlarge);
                box = box is { } b ? RectangleF.Union(b, at) : at;
            }
            if (box is { } all) found.Add(new TextLine(Text(line.Text()), all));
        }
        return found;
    }

    private static IOcrEngine? English(IOcrEngineStatics engines)
    {
        var languages = Factory<ILanguageFactory>("Windows.Globalization.Language");
        foreach (var tag in new[] { "en-US", "en-GB", "en" })
        {
            WindowsCreateString(tag, (uint)tag.Length, out var name);
            try
            {
                var language = languages.CreateLanguage(name);
                if (engines.IsLanguageSupported(language) != 0 && engines.FromLanguage(language) is { } engine) return engine;
            }
            finally { WindowsDeleteString(name); }
        }
        return null;
    }

    private static string Text(IntPtr text)
    {
        try { return Marshal.PtrToStringUni(WindowsGetStringRawBuffer(text, out var length), (int)length); }
        finally { WindowsDeleteString(text); }
    }

    private static T Factory<T>(string name) where T : class
    {
        WindowsCreateString(name, (uint)name.Length, out var text);
        try
        {
            var id = typeof(T).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text, ref id, out var factory));
            return (T)factory;
        }
        finally { WindowsDeleteString(text); }
    }

    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr name, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, uint length, out IntPtr result);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr text);
    [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr text, out uint length);

    // Windows' own interfaces, as in its headers. Each starts with the three functions every one of them has; the order is what counts.
#pragma warning disable IDE0051
    [StructLayout(LayoutKind.Sequential)] private struct Box { public float X, Y, Width, Height; }

    [ComImport, Guid("5bffa85a-3384-3540-9940-699120d428a8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOcrEngineStatics
    {
        void Ids(); void ClassName(); void Trust();
        uint MaxImageDimension();
        void Languages();
        byte IsLanguageSupported([MarshalAs(UnmanagedType.IUnknown)] object language);
        IOcrEngine? FromLanguage([MarshalAs(UnmanagedType.IUnknown)] object language);
        IOcrEngine? FromUserLanguages();
    }

    [ComImport, Guid("5a14bc41-5b76-3140-b680-8825562683ac"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOcrEngine { void Ids(); void ClassName(); void Trust(); IResultOperation RecognizeAsync([MarshalAs(UnmanagedType.IUnknown)] object bitmap); }

    [ComImport, Guid("c7d7118e-ae36-59c0-ac76-7badee711c8b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IResultOperation { void Ids(); void ClassName(); void Trust(); void SetCompleted(); void GetCompleted(); IOcrResult GetResults(); }

    [ComImport, Guid("00000036-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAsyncInfo { void Ids(); void ClassName(); void Trust(); uint Id(); int Status(); }

    [ComImport, Guid("9bd235b2-175b-3d6a-92e2-388c206e2f63"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOcrResult { void Ids(); void ClassName(); void Trust(); ILines Lines(); }

    [ComImport, Guid("60c76eac-8875-5ddb-a19b-65a3936279ea"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILines { void Ids(); void ClassName(); void Trust(); IOcrLine GetAt(uint index); uint Size(); }

    [ComImport, Guid("0043a16f-e31f-3a24-899c-d444bd088124"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOcrLine { void Ids(); void ClassName(); void Trust(); IWords Words(); IntPtr Text(); }

    [ComImport, Guid("805a60c7-df4f-527c-86b2-e29e439a83d2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWords { void Ids(); void ClassName(); void Trust(); IOcrWord GetAt(uint index); uint Size(); }

    [ComImport, Guid("3c2a477a-5cd9-3525-ba2a-23d1e0a68a1d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOcrWord { void Ids(); void ClassName(); void Trust(); Box BoundingRect(); }

    [ComImport, Guid("df0385db-672f-4a9d-806e-c2442f343e86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISoftwareBitmapStatics
    {
        void Ids(); void ClassName(); void Trust(); void Copy(); void Convert(); void ConvertWithAlpha();
        [return: MarshalAs(UnmanagedType.IUnknown)] object CreateCopyFromBuffer([MarshalAs(UnmanagedType.IUnknown)] object buffer, int format, int width, int height);
    }

    [ComImport, Guid("320b7e22-3cb0-4cdf-8663-1d28910065eb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICryptographicBufferStatics
    {
        void Ids(); void ClassName(); void Trust(); void Compare(); void GenerateRandom(); void GenerateRandomNumber();
        [return: MarshalAs(UnmanagedType.IUnknown)] object CreateFromByteArray(uint length, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] byte[] value);
    }

    [ComImport, Guid("9b0252ac-0c27-44f8-b792-9793fb66c63e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILanguageFactory { void Ids(); void ClassName(); void Trust(); [return: MarshalAs(UnmanagedType.IUnknown)] object CreateLanguage(IntPtr tag); }
#pragma warning restore IDE0051
}
