using System.Collections.Generic;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Smooth;

partial class Desktop
{
    const int CellWidth = 108;
    static int CellHeight => 93 + Math.Max(0, iconSize - 32);
    record struct Cell(int X, int Y, string? Display = null);
    static readonly string Locations = Path.Combine(Home, "desktop-icons.json");

    static Dictionary<string, Cell> Positions(string file)
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Dictionary<string, Cell>>(File.ReadAllBytes(file)) is { } saved)
                return new(saved, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    static void SavePositions(string file, Dictionary<string, Cell> positions)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(positions)); File.Move(temp, file, true); }
        finally { File.Delete(temp); }
    }

    static double Pitch(double size, int count, int cell) => count <= 1 ? cell : Math.Max(cell, (size - cell) / (count - 1));
    static int Slot(double point, double pitch, int cell) => (int)Math.Floor((point + (pitch - cell) / 2) / pitch);

    static void LabelHeight(Border tile, bool expand, double top, double height)
    {
        var text = (TextBlock)((StackPanel)((Button)tile.Child).Content).Children[1];
        text.MaxHeight = expand ? double.PositiveInfinity : 36;
        text.TextTrimming = expand ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        tile.Height = expand ? double.NaN : CellHeight;
        Panel.SetZIndex(tile, expand ? 1 : 0);
        if (expand)
        {
            tile.Measure(new Size(CellWidth, double.PositiveInfinity));
            top = Math.Max(0, Math.Min(top, height - tile.DesiredSize.Height));
        }
        Canvas.SetTop(tile, top);
    }

    // Sample only the wallpaper. One quarter-size blur serves all selected tiles on this screen.
    static BitmapSource Frost(Brush wallpaper, Size size)
    {
        int w = Math.Max(1, (int)Math.Ceiling(size.Width / 4)), h = Math.Max(1, (int)Math.Ceiling(size.Height / 4));
        var layer = new DrawingVisual { Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 5 } };
        var area = new Rect(0, 0, w, h);
        using (var dc = layer.RenderOpen())
        {
            dc.DrawRectangle(wallpaper, null, area);
            dc.DrawRectangle(Paint("#30263246"), null, area);
        }
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(layer);
        result.Freeze();
        return result;
    }

    static Dictionary<string, Cell> Place(string[] paths, Dictionary<string, Cell> saved, int rows, int columns, bool clock = false)
    {
        var occupied = new HashSet<Cell>();
        if (clock && rows > 2 && columns >= 3)
            for (int x = columns - 2; x < columns; x++)
                for (int y = 0; y < 2; y++) occupied.Add(new(x, y));
        var placed = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
            if (saved.TryGetValue(path, out var cell) && cell.X >= 0 && cell.X < columns && cell.Y >= 0 && cell.Y < rows && occupied.Add(cell with { Display = null }))
                placed[path] = cell with { Display = null };
        int n = 0;
        foreach (var path in paths)
        {
            if (placed.ContainsKey(path)) continue;
            Cell cell;
            do { cell = new Cell(n / rows, n % rows); n++; } while (!occupied.Add(cell));
            placed[path] = cell;
        }
        return placed;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint WindowFromPoint(long point);
    static Thickness IconMargin(string[] config)
    {
        bool top = Scalar(config, "bar", "edge") == "top";
        int bar = Scalar(config, "general", "size") switch { "large" => 68, "larger" => 78, _ => 60 };
        return new Thickness(4, top ? bar : 4, 4, top ? 4 : bar);
    }

    static ScrollViewer IconGrid(Thickness margin, Grid root, string display, bool clock)
    {
        var saved = demo ? new() : Positions(Locations);
        var all = Paths();
        var removed = icons.Keys.Except(all, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var key in removed) icons.Remove(key);
        if (removed.Length > 0) QueueIconSave();
        var paths = all.Where(p => DisplayFor(saved.GetValueOrDefault(p).Display) == display).ToArray();
        var selected = new HashSet<string>();
        var buttons = new Dictionary<string, Border>();
        var canvas = new Canvas { Background = Brushes.Transparent };
        var scroll = new ScrollViewer
        {
            Content = canvas,
            Tag = clock,
            Margin = margin,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var band = new Border
        {
            Background = Card,
            BorderBrush = Accent,
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        int rows = 1, columns = 1, anchor = -1;
        double stepX = CellWidth, stepY = CellHeight;
        Cell At(Point p) => new(Slot(p.X, stepX, CellWidth), Slot(p.Y, stepY, CellHeight));
        Dictionary<string, Cell> positions = new();
        string? drag = null;
        Point start = default;
        bool moving = false;
        BitmapSource? frost = null;
        void Layout()
        {
            rows = Math.Max(1, (int)scroll.ViewportHeight / CellHeight);
            columns = Math.Max(1, (int)scroll.ViewportWidth / CellWidth);
            stepX = Pitch(scroll.ViewportWidth, columns, CellWidth);
            stepY = Pitch(scroll.ViewportHeight, rows, CellHeight);
            positions = Place(paths, saved, rows, columns, clock);
            canvas.Width = Math.Max(scroll.ViewportWidth, positions.Values.Select(p => p.X).DefaultIfEmpty().Max() * stepX + CellWidth);
            foreach (var (path, cell) in positions)
            {
                Canvas.SetLeft(buttons[path], cell.X * stepX);
                Canvas.SetTop(buttons[path], cell.Y * stepY);
            }
            frost = null;
            if (selected.Count > 0) Mark();
        }
        void Mark()
        {
            var size = root.RenderSize;
            var origin = canvas.IsLoaded ? canvas.TranslatePoint(new Point(), root) : new Point();
            foreach (var (path, tile) in buttons)
            {
                bool active = selected.Contains(path);
                bool expand = active && selected.Count == 1;
                if (positions.TryGetValue(path, out var cell)) LabelHeight(tile, expand, cell.Y * stepY, scroll.ViewportHeight);
                if (!active || size.Width <= 0 || size.Height <= 0)
                {
                    tile.Background = Brushes.Transparent;
                    continue;
                }
                frost ??= Frost(root.Background, size);
                var crop = new Rect((origin.X + Canvas.GetLeft(tile)) / size.Width, (origin.Y + Canvas.GetTop(tile)) / size.Height,
                    CellWidth / size.Width, (expand ? tile.DesiredSize.Height : CellHeight) / size.Height);
                if (tile.Background is not ImageBrush brush || brush.ImageSource != frost || brush.Viewbox != crop)
                    tile.Background = new ImageBrush(frost) { Viewbox = crop };
            }
        }
        void Pick(string path)
        {
            int index = Array.IndexOf(paths, path);
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && anchor >= 0)
            {
                selected.Clear();
                selected.UnionWith(paths[Math.Min(index, anchor)..(Math.Max(index, anchor) + 1)]);
            }
            else
            {
                if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) selected.Clear();
                if (!selected.Add(path)) selected.Remove(path);
                anchor = index;
            }
            Mark();
        }
        void MoveGroup(Point at)
        {
            if (drag == null || !positions.TryGetValue(drag, out var from) || selected.Count == 0) return;
            var group = selected.Select(p => positions[p]).ToArray();
            var to = At(at);
            int dx = Math.Clamp(to.X - from.X, -group.Min(c => c.X),
                Math.Max(columns - 1, positions.Values.Max(c => c.X)) - group.Max(c => c.X));
            int dy = Math.Clamp(to.Y - from.Y, -group.Min(c => c.Y), rows - 1 - group.Max(c => c.Y));
            saved.Clear();
            foreach (string path in selected) saved[path] = new(positions[path].X + dx, positions[path].Y + dy);
            var targets = saved.Values.ToHashSet();
            foreach (var entry in positions)
                if (!targets.Contains(entry.Value)) saved.TryAdd(entry.Key, entry.Value);
            Layout();
            saved = new(positions, StringComparer.OrdinalIgnoreCase);
            if (!demo) FileActions.Try(() => SaveDisplay(display, saved));
        }
        root.Tag = (Action<string[], Point>)((files, point) =>
        {
            var at = root.TranslatePoint(point, canvas);
            int x = Math.Clamp(At(at).X, 0, columns - 1);
            int y = Math.Clamp(At(at).Y, 0, rows - 1);
            var proposed = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in files)
            {
                proposed[path] = new Cell(x, y);
                if (++y == rows) { x++; y = 0; }
            }
            foreach (var (path, cell) in positions) proposed.TryAdd(path, cell);
            SaveDisplay(display, Place(proposed.Keys.ToArray(), proposed, rows, columns, clock));
            refresh = true;
        });
        ContextMenu? fileMenu = null;
        foreach (var path in paths)
        {
            bool bin = path == BinPath;
            string name = bin ? T("Recycle Bin", "Kosz") : path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
            void Activate()
            {
                if (demo) return;
                if (bin) FileActions.Bin(); else Open(path);
            }
            var text = Label(name, 13, Brushes.White);
            text.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1 };
            text.TextWrapping = TextWrapping.Wrap;
            text.MaxHeight = 36;
            text.TextAlignment = TextAlignment.Center;
            text.Margin = new Thickness(0, 6, 0, 0);
            var btn = ActionButton(name, Activate, bare: true);
            btn.Margin = new Thickness(0, 3, 0, 3);
            btn.Padding = new Thickness(4, 8, 4, 8);
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Content = new StackPanel { Children = { Icon(path), text } };
            btn.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(btn, name);
            var tile = new Border { Tag = path, Child = btn, Width = CellWidth, Height = CellHeight, MinHeight = CellHeight, CornerRadius = new CornerRadius(10), Background = Brushes.Transparent };
            buttons[path] = tile;
            canvas.Children.Add(tile);
            tile.PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (e.ClickCount == 2) { FileActions.Try(Activate); return; }
                if (!selected.Contains(path) || Keyboard.Modifiers != ModifierKeys.None) Pick(path);
                start = e.GetPosition(canvas);
                drag = path;
                canvas.CaptureMouse();
            };
            tile.PreviewMouseRightButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (!selected.Contains(path) || selected.Contains(BinPath)) { selected.Clear(); selected.Add(path); Mark(); }
            };
            if (bin)
            {
                tile.ContextMenu = BinMenu(tile);
                continue;
            }
            tile.ContextMenuOpening += (_, e) =>
            {
                if (demo) { e.Handled = true; return; }
                if (!selected.Contains(path) || selected.Contains(BinPath)) { selected.Clear(); selected.Add(path); Mark(); }
                var files = selected.ToArray();
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && FileActions.NativeMenu(Window.GetWindow(tile), files))
                {
                    e.Handled = true;
                    return;
                }
                FileMenu(tile.ContextMenu!, tile, files);
            };
            if (!demo) tile.ContextMenu = fileMenu ??= Menu();
        }
        canvas.Children.Add(band);
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled) return;
            selected.Clear(); Mark();
            start = e.GetPosition(canvas);
            canvas.CaptureMouse();
            e.Handled = true;
        };
        canvas.MouseMove += (_, e) =>
        {
            if (!canvas.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
            var point = e.GetPosition(canvas);
            if (!moving && (point - start).Length < SystemParameters.MinimumHorizontalDragDistance) return;
            moving = true;
            if (drag != null)
            {
                var screen = canvas.PointToScreen(point);
                var hwnd = new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(root)).Handle;
                var hit = WindowFromPoint(((long)(int)screen.Y << 32) | (uint)(int)screen.X);
                if (!demo && selected.Count > 0 && !selected.Contains(BinPath) && (hit != hwnd || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
                {
                    canvas.ReleaseMouseCapture();
                    dragged = selected.ToArray();
                    try
                    {
                        FileActions.Try(() => DragDrop.DoDragDrop(canvas, new DataObject(DataFormats.FileDrop, dragged), DragDropEffects.Copy | DragDropEffects.Move));
                    }
                    finally { dragged = null; }
                    return;
                }
                foreach (var path in selected)
                {
                    var tile = buttons[path];
                    if (tile.Background is ImageBrush) tile.Background = Card;
                    tile.RenderTransform = new TranslateTransform(point.X - start.X, point.Y - start.Y);
                }
                return;
            }
            var rect = new Rect(start, point);
            band.Width = rect.Width;
            band.Height = rect.Height;
            Canvas.SetLeft(band, rect.X);
            Canvas.SetTop(band, rect.Y);
            band.Visibility = Visibility.Visible;
            selected.Clear();
            foreach (var (path, cell) in positions)
                if (rect.IntersectsWith(new Rect(cell.X * stepX + 12, cell.Y * stepY + 8, CellWidth - 24, CellHeight - 16))) selected.Add(path);
            Mark();
        };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (!canvas.IsMouseCaptured) return;
            if (moving && drag != null)
            {
                var at = e.GetPosition(canvas);
                var target = positions.FirstOrDefault(p => p.Value == At(at) && !selected.Contains(p.Key)).Key;
                if (!demo && !selected.Contains(BinPath) && IsDropTarget(target))
                {
                    var files = selected.ToArray();
                    canvas.ReleaseMouseCapture();
                    FileActions.Try(() => DropOn(target!, files, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)));
                }
                else MoveGroup(at);
            }
            else if (drag != null && Keyboard.Modifiers == ModifierKeys.None) Pick(drag);
            canvas.ReleaseMouseCapture();
            e.Handled = true;
        };
        canvas.LostMouseCapture += (_, _) =>
        {
            foreach (var tile in buttons.Values) tile.RenderTransform = Transform.Identity;
            if (moving && drag != null) Mark();
            moving = false; drag = null; band.Visibility = Visibility.Collapsed;
        };
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0) Layout();
            else if (e.HorizontalChange != 0 && selected.Count > 0) Mark();
        };
        scroll.Loaded += (_, _) => Layout();
        Layout();
        return scroll;
    }

    static void CheckPositions()
    {
        Check(IconMargin([]).Top == 4 && IconMargin(["[bar]", "edge = \"top\""]).Top == 60);
        foreach (int width in new[] { 1358, 1912, 2552, 3832 })
        {
            int columns = width / CellWidth;
            double step = Pitch(width, columns, CellWidth);
            Check(Math.Abs((columns - 1) * step + CellWidth - width) < 0.01 && Slot(width - 1, step, CellWidth) == columns - 1);
        }
        Check(Place(["A", "B"], new() { ["A"] = new(7, 0), ["B"] = new(7, 3) }, 6, 8, true) is var grid && grid["A"].X != 7 && grid["B"].X == 7);
        var paths = new[] { "A", "B", "C", "D" };
        var saved = Place(paths, new() { ["A"] = new(1, 1), ["B"] = new(1, 1, "other"), ["C"] = new(8, 0) }, 2, 2);
        Check(saved["A"] == new Cell(1, 1) && saved.Values.Distinct().Count() == 4);
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            SavePositions(file, saved); Check(Positions(file)["A"] == new Cell(1, 1));
            ScreensOnline.Add("second"); Check(DisplayFor("second") == "second" && DisplayFor("missing") == ""); ScreensOnline.Clear();
        }
        finally { File.Delete(file); }
    }
}
