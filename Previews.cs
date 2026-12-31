using System.Collections.Generic;
using System.IO.Compression;
using System.Numerics;
using System.Windows.Media.Imaging;

namespace Smooth;

partial class Desktop
{
    static readonly System.Threading.SemaphoreSlim Decoders = new(2);
    static bool SupportsPreview(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".webp" or ".heic" or ".stl" or ".3mf";

    static async void LoadPreview(Image icon, string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return;
        await Decoders.WaitAsync();
        try
        {
            if (!icon.IsLoaded) return;
            var bitmap = await System.Threading.Tasks.Task.Run(() => PreviewFile(path));
            if (bitmap == null || !icon.IsLoaded) return;
            icon.Width = 58;
            icon.Height = 40;
            icon.Source = bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or
            NotSupportedException or InvalidOperationException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException) { }
        finally { Decoders.Release(); }
    }

    static BitmapSource? PreviewFile(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > 64 * 1024 * 1024 || (file.Attributes & (FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0) return null;
        using var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        switch (file.Extension.ToLowerInvariant())
        {
            case ".stl": return ModelPreview(input);
            case ".3mf":
                using (var zip = new ZipArchive(input))
                {
                    var thumb = zip.GetEntry("Metadata/thumbnail.png") ?? zip.GetEntry("Metadata/plate_1.png") ??
                        zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/thumbnail.png", StringComparison.OrdinalIgnoreCase));
                    if (thumb == null || thumb.Length > 4 * 1024 * 1024) return null;
                    using var data = thumb.Open();
                    var bytes = new byte[thumb.Length];
                    data.ReadExactly(bytes);
                    using var png = new MemoryStream(bytes, false);
                    return DecodePreview(png);
                }
            default: return DecodePreview(input);
        }
    }

    static BitmapSource DecodePreview(Stream input)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.DecodePixelWidth = 112;
        img.StreamSource = input;
        img.EndInit();
        img.Freeze();
        return img;
    }

    // Orthographic preview with a small depth buffer. Both binary and text STL use the same projection.
    static BitmapSource? ModelPreview(Stream input)
    {
        const int size = 96, maxVertices = 600000;
        var vertices = new List<Vector3>();
        var basis = Matrix4x4.CreateRotationZ(.64f) * Matrix4x4.CreateRotationX(-.98f);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        void Add(Vector3 point)
        {
            var v = Vector3.Transform(point, basis);
            if (!float.IsFinite(v.X + v.Y + v.Z) || vertices.Count >= maxVertices) throw new InvalidDataException();
            vertices.Add(v);
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        using var reader = new BinaryReader(input);
        input.Position = 80;
        uint count = input.Length >= 84 ? reader.ReadUInt32() : 0;
        if (count > 0 && input.Length == 84 + 50L * count)
        {
            if (count > maxVertices / 3) return null;
            for (int i = 0; i < count; i++)
            {
                input.Position += 12;
                for (int j = 0; j < 3; j++) Add(new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                input.Position += 2;
            }
        }
        else
        {
            if (input.Length > 16 * 1024 * 1024) return null;
            input.Position = 0;
            using var text = new StreamReader(input, leaveOpen: true);
            while (text.ReadLine() is string line)
            {
                if (!line.AsSpan().TrimStart().StartsWith("vertex", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 4) return null;
                float Number(int n) => float.Parse(parts[n], System.Globalization.CultureInfo.InvariantCulture);
                Add(new(Number(1), Number(2), Number(3)));
            }
        }
        float extent = Math.Max(max.X - min.X, max.Y - min.Y);
        if (vertices.Count == 0 || vertices.Count % 3 != 0 || !float.IsFinite(extent) || extent <= 0) return null;
        var pixels = new uint[size * size];
        var depth = Enumerable.Repeat(float.NegativeInfinity, pixels.Length).ToArray();
        Vector3 Project(Vector3 v) => (v - min - (max - min) / 2) / extent * new Vector3(90, -90, 90) + new Vector3(48, 48, 0);
        long work = 0;
        for (int i = 0; i < vertices.Count; i += 3)
        {
            var a = Project(vertices[i]);
            var b = Project(vertices[i + 1]);
            var c = Project(vertices[i + 2]);
            var u = b - a;
            var v = c - a;
            var n = Vector3.Cross(u, v);
            if (!float.IsFinite(n.LengthSquared()) || Math.Abs(n.Z) < .001f) continue;
            var light = Math.Abs(Vector3.Dot(Vector3.Normalize(n), new Vector3(-.4f, -.7f, .58f)));
            uint color = 0xff000000 | (uint)(80 + light * 120) << 16 | (uint)(118 + light * 116) << 8 | (uint)(161 + light * 92);
            var low = Vector3.Min(a, Vector3.Min(b, c));
            var high = Vector3.Max(a, Vector3.Max(b, c));
            work += ((int)(high.Y - low.Y) + 2) * ((int)(high.X - low.X) + 2);
            if (work > 16000000) return null;
            for (int y = Math.Max(0, (int)low.Y); y <= high.Y && y < size; y++)
            for (int x = Math.Max(0, (int)low.X); x <= high.X && x < size; x++)
            {
                float s = ((x - a.X) * v.Y - (y - a.Y) * v.X) / n.Z;
                float t = ((y - a.Y) * u.X - (x - a.X) * u.Y) / n.Z;
                if (s < 0 || t < 0 || s + t > 1) continue;
                float z = a.Z + u.Z * s + v.Z * t;
                int at = y * size + x;
                if (z <= depth[at]) continue;
                depth[at] = z;
                pixels[at] = color;
            }
        }
        if (!pixels.Any(p => p != 0)) return null;
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    static void CheckPreviews()
    {
        using var text = new MemoryStream(System.Text.Encoding.ASCII.GetBytes("vertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\n"));
        Check(ModelPreview(text) is { IsFrozen: true });
        using var empty = new MemoryStream();
        Check(ModelPreview(empty) == null && !SupportsPreview("x.jpg.exe"));
    }
}
