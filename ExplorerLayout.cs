using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Smooth;

partial class Desktop
{
    static readonly string PendingLayout = Path.Combine(Home, "explorer-icons.pending.json");
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    static nint ExplorerList()
    {
        foreach (var cls in new[] { "Progman", "WorkerW" })
        {
            nint host = 0;
            while ((host = FindWindowEx(0, host, cls, null)) != 0)
            {
                var view = FindWindowEx(host, 0, "SHELLDLL_DefView", null);
                if (view != 0 && FindWindowEx(view, 0, "SysListView32", null) is var list && list != 0) return list;
            }
        }
        return 0;
    }

    static string ExplorerName(string path)
    {
        if (path == BinPath) return T("Recycle Bin", "Kosz");
        return SHGetFileInfo(path, 0, out Info info, (uint)Marshal.SizeOf<Info>(), 0x200) != 0
            ? info.Name : Path.GetFileName(path);
    }

    static void ExportExplorer()
    {
        // UI Automation reports physical screen bounds, including negative monitor origins.
        var list = ExplorerList();
        if (list == 0) throw new IOException("Explorer desktop unavailable.");
        var prefs = Read();
        iconSize = prefs.IconSize is 24 or 48 ? prefs.IconSize : 32;
        var margin = IconMargin(Look());
        var names = Paths().GroupBy(ExplorerName, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single(), StringComparer.CurrentCultureIgnoreCase);
        var icons = AutomationElement.FromHandle(list).FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
        var entries = icons.Cast<AutomationElement>().Select(i => (i.Current.Name, Bounds: i.Current.BoundingRectangle))
            .Where(i => !i.Bounds.IsEmpty && names.ContainsKey(i.Name)).ToArray();
        var snapshot = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
        EnumDisplayMonitors(0, 0, (nint monitor, nint dc, ref Area r, nint data) =>
        {
            DisplayInfo info = new() { Size = Marshal.SizeOf<DisplayInfo>() };
            if (!GetMonitorInfoW(monitor, ref info)) return true;
            bool primary = (info.Flags & 1) != 0;
            double scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
            var bounds = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            double width = bounds.Width / scale - margin.Left - margin.Right, height = bounds.Height / scale - margin.Top - margin.Bottom;
            int cols = Math.Max(1, (int)(width / CellWidth));
            int rows = Math.Max(1, (int)(height / CellHeight));
            var cells = new Dictionary<string, Cell>();
            foreach (var (name, box) in entries)
            {
                var center = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                if (!bounds.Contains(center)) continue;
                int x = Math.Clamp(Slot((center.X - bounds.X) / scale - margin.Left, Pitch(width, cols, CellWidth), CellWidth), 0, cols - 1);
                int y = Math.Clamp(Slot((center.Y - bounds.Y) / scale - margin.Top, Pitch(height, rows, CellHeight), CellHeight), 0, rows - 1);
                // Keep neighbouring icons together when Explorer uses a denser grid.
                int slot = x * rows + y;
                while (cells.ContainsValue(new(slot / rows, slot % rows))) slot++;
                cells[names[name]] = new(slot / rows, slot % rows);
            }
            foreach (var (path, cell) in cells) snapshot[path] = cell with { Display = primary ? "" : info.Name };
            return true;
        }, 0);
        if (snapshot.Count == 0) throw new IOException("No matching desktop icons.");
        SavePositions(PendingLayout, snapshot);
    }

    static void ImportOnce(string pending, string target)
    {
        if (!File.Exists(pending)) return;
        var layout = Positions(pending);
        if (layout.Count == 0) return;
        if (File.Exists(target))
            File.Replace(pending, target, target + ".before-import.bak");
        else File.Move(pending, target);
    }

    static void CheckExplorerImport()
    {
        string target = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        string pending = target + ".pending";
        try
        {
            SavePositions(target, new() { ["A"] = new(0, 2) });
            SavePositions(pending, new() { ["A"] = new(3, 1, "second") });
            ImportOnce(pending, target);
            Check(!File.Exists(pending) && Positions(target)["A"] == new Cell(3, 1, "second"));
            Check(Positions(target + ".before-import.bak")["A"] == new Cell(0, 2));
            SavePositions(target, new() { ["A"] = new(2, 0) });
            ImportOnce(pending, target);
            Check(Positions(target)["A"] == new Cell(2, 0));
        }
        finally { File.Delete(pending); File.Delete(target); File.Delete(target + ".before-import.bak"); }
    }
}
