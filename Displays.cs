using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Smooth;

partial class Desktop
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayInfo
    {
        public int Size;
        public Area Bounds, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    }
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor, ref DisplayInfo info);
    static readonly HashSet<string> ScreensOnline = [];
    static string[]? dragged;
    static string DisplayFor(string? saved) => saved != null && ScreensOnline.Contains(saved) ? saved : "";
    static string? Wallpaper(string display)
    {
        var file = WallpaperFile(display);
        if (File.Exists(file))
        {
            var path = File.ReadAllText(file);
            if (File.Exists(path)) return path;
        }
        return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "Wallpaper", null) as string;
    }

    static async void ChooseWallpaper(string display)
    {
        try
        {
            await PickWallpaper(display);
            refresh = true;
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Smooth"); }
    }

    static void SaveDisplay(string display, Dictionary<string, Cell> layout)
    {
        var all = Positions(Locations);
        foreach (var (path, cell) in layout) all[path] = cell with { Display = display };
        SavePositions(Locations, all);
    }

    static void ArrangeIcons(string display, int rows, string key)
    {
        var all = Positions(Locations);
        var paths = Paths().Where(p => DisplayFor(all.GetValueOrDefault(p).Display) == display);
        paths = key switch
        {
            "date" => paths.OrderByDescending(p => p == BinPath ? DateTime.MaxValue : File.GetLastWriteTimeUtc(p)),
            "size" => paths.OrderByDescending(p => p == BinPath ? long.MaxValue : File.Exists(p) ? new FileInfo(p).Length : 0),
            "type" => paths.OrderBy(p => p == BinPath ? "" : Directory.Exists(p) ? " " : Path.GetExtension(p), StringComparer.CurrentCultureIgnoreCase),
            _ => paths
        };
        SaveDisplay(display, Place(paths.ToArray(), new(), Math.Max(1, rows), 1));
        refresh = true;
    }

    static bool IsDropTarget(string? path) => path != null && (path == BinPath || Directory.Exists(path) ||
        Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk");

    static void DropOn(string target, string[] paths, bool move)
    {
        if (paths.Contains(target, StringComparer.OrdinalIgnoreCase) || paths.Length == 0 ||
            paths.Any(p => !Path.IsPathFullyQualified(p) || !Path.Exists(p))) return;
        if (target == BinPath)
        {
            RecycleDrop(paths, Read().ConfirmRecycleDrop);
            UpdateBin();
        }
        else if (Directory.Exists(target))
        {
            if (move && MessageBox.Show(T("Move files to ", "Przenieść pliki do ") + target + "?", "Smooth",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            FileActions.Transfer(paths, target, move);
        }
        else
        {
            var start = ApplicationDrop(target, paths);
            Process.Start(start)?.Dispose();
        }
    }

    static ProcessStartInfo ApplicationDrop(string path, string[] files)
    {
        // Only start applications. Never pass dropped paths to a script or a document association.
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
            try
            {
                dynamic link = shell.CreateShortcut(path);
                try
                {
                    if (!Path.GetExtension((string)link.TargetPath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                        throw new IOException(T("Choose an application shortcut.", "Wybierz skrót do aplikacji."));
                }
                finally { Marshal.ReleaseComObject(link); }
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        else if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new IOException(path);
        var start = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)! };
        foreach (var file in files) start.ArgumentList.Add(file);
        return start;
    }

    static void DropFiles(Grid root)
    {
        root.AllowDrop = true;
        static string? Target(object source)
        {
            for (var node = source as DependencyObject; node is System.Windows.Media.Visual; node = VisualTreeHelper.GetParent(node))
                if (node is Border { Tag: string path } && IsDropTarget(path) && dragged?.Contains(path) != true) return path;
            return null;
        }
        root.PreviewDragOver += (_, e) =>
        {
            e.Handled = true;
            var target = Target(e.OriginalSource);
            bool move = target == BinPath || (target == null && dragged != null) ||
                ((target == null || Directory.Exists(target)) && e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey));
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ?
                (move ? DragDropEffects.Move : DragDropEffects.Copy) & e.AllowedEffects : DragDropEffects.None;
        };
        root.PreviewDrop += (_, e) =>
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
            var target = Target(e.OriginalSource);
            bool move = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey);
            FileActions.Try(() =>
            {
                if (dragged != null && target == null)
                {
                    if (root.Tag is Action<string[], Point> place) place(dragged, e.GetPosition(root));
                    e.Effects = DragDropEffects.Move;
                    return;
                }
                if (target != null)
                {
                    bool moving = target == BinPath || (move && Directory.Exists(target));
                    if (!e.AllowedEffects.HasFlag(moving ? DragDropEffects.Move : DragDropEffects.Copy)) return;
                    DropOn(target, paths, moving);
                    // The target handles recycling or moving. The source must not delete files a second time.
                    if (!moving) e.Effects = DragDropEffects.Copy;
                    return;
                }
                var effect = move ? DragDropEffects.Move : DragDropEffects.Copy;
                if (!e.AllowedEffects.HasFlag(effect)) return;
                var directory = Folders[0];
                if (move && MessageBox.Show(T("Move files to ", "Przenieść pliki do ") + directory + "?", "Smooth",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                FileActions.Transfer(paths, directory, move);
                if (root.Tag is Action<string[], Point> drop)
                    drop(paths.Select(p => Path.Combine(directory, Path.GetFileName(p))).ToArray(), e.GetPosition(root));
                e.Effects = effect;
            });
        };
    }
}
