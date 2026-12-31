using System.Collections.Generic;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Smooth;

partial class Desktop
{
    const int CacheLimit = 8 * 1024 * 1024;
    static readonly string IconFile = Path.Combine(Home, "desktop-icons-v1.bin");
    static readonly Dictionary<string, BitmapSource> icons = new(StringComparer.OrdinalIgnoreCase);
    static readonly DispatcherTimer saveIcons = new() { Interval = TimeSpan.FromSeconds(1) };

    // Only shell icons go into this cache. Photo and model previews stay in memory.
    static void ReadIcons(string file, Dictionary<string, BitmapSource> target)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > CacheLimit) return;
            using var input = new BinaryReader(File.OpenRead(file));
            while (input.BaseStream.Position < input.BaseStream.Length)
            {
                string key = input.ReadString();
                int w = input.ReadByte(), h = input.ReadByte();
                if (w is 0 or > 128 || h is 0 or > 128 || target.Count >= 2048) throw new InvalidDataException();
                var pixels = input.ReadBytes(w * h * 4);
                if (pixels.Length != w * h * 4) throw new EndOfStreamException();
                var icon = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
                icon.Freeze();
                target[key] = icon;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or ArgumentException)
        { target.Clear(); }
    }

    static void WriteIcons(string file, KeyValuePair<string, BitmapSource>[] entries)
    {
        var temp = file + ".tmp";
        try
        {
            using (var output = new BinaryWriter(File.Create(temp)))
            {
                int count = 0;
                foreach (var (path, icon) in entries)
                {
                    if (icon.PixelWidth > 128 || icon.PixelHeight > 128) continue;
                    int w = icon.PixelWidth, h = icon.PixelHeight;
                    if (++count > 2048 || output.BaseStream.Position + w * h * 4 + path.Length * 3 + 8 > CacheLimit) break;
                    var pixels = new byte[w * h * 4];
                    BitmapSource src = icon.Format == PixelFormats.Pbgra32 ? icon : new FormatConvertedBitmap(icon, PixelFormats.Pbgra32, null, 0);
                    src.CopyPixels(pixels, w * 4, 0);
                    output.Write(path);
                    output.Write((byte)w);
                    output.Write((byte)h);
                    output.Write(pixels);
                }
            }
            File.Move(temp, file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or
            InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    static void QueueIconSave()
    {
        saveIcons.Stop();
        saveIcons.Start();
    }

    static void CheckIconCache(BitmapSource icon)
    {
        var file = Path.GetTempFileName();
        try
        {
            var saved = new Dictionary<string, BitmapSource>();
            WriteIcons(file, [new("Próba", icon)]);
            ReadIcons(file, saved);
            Check(saved["Próba"].IsFrozen && saved["Próba"].PixelWidth == icon.PixelWidth);
            File.WriteAllBytes(file, [1, 65, 32, 32, 0]);
            ReadIcons(file, saved);
            Check(saved.Count == 0);
        }
        finally { File.Delete(file); }
    }
}
