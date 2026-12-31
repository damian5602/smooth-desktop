using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Smooth;

partial class Desktop
{
    [StructLayout(LayoutKind.Sequential)] struct Area { public int Left, Top, Right, Bottom; }
    delegate bool Monitor(nint display, nint dc, ref Area rect, nint data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, Monitor callback, nint data);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint order, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint h, int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(nint h, int index, int value);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd, int flags);
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd, int command);
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern bool PostMessageW(nint window, int msg, nint w, nint l);

    // Keep Smooth above the native wallpaper if Windows Settings needed Explorer.
    static nint DesktopOrder(nint window)
    {
        if (GetShellWindow() == 0) return 1;
        var host = GetAncestor(ExplorerList(), 2);
        if (host == 0) return 1;
        var previous = GetWindow(host, 3); // GW_HWNDPREV
        return previous == window ? GetWindow(window, 3) : previous;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Info
    {
        public nint Icon;
        public int Index;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern nint SHGetFileInfo(string path, uint attr, out Info info, uint size, uint flags);

    static readonly string[] Folders = [Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)];
    static readonly System.Collections.Generic.List<Window> Windows = [];
    static readonly System.Collections.Generic.List<FileSystemWatcher> Watchers = [];
    static readonly TextBlock Time = new(), Date = new();
    static bool demo;
    static volatile bool refresh;
    const string BinPath = "shell:RecycleBinFolder";

    // Shell extensions need an STA with a message pump. Keep their I/O off the desktop dispatcher.
    static readonly Lazy<Task<Dispatcher>> ShellReader = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Desktop icons and commands" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    });

    static BitmapSource? ReadIcon(string path)
    {
        if (SHGetFileInfo(path, 0, out Info info, (uint)Marshal.SizeOf<Info>(), 0x100) == 0 || info.Icon == 0)
        {
            StockIcon fallback = new() { Size = Marshal.SizeOf<StockIcon>() };
            if (SHGetStockIconInfo(0, 0x100, ref fallback) != 0 || fallback.Icon == 0) return null;
            info.Icon = fallback.Icon;
        }
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is ArgumentException or COMException or System.ComponentModel.Win32Exception) { return null; }
        finally { DestroyIcon(info.Icon); }
    }

    static UIElement Icon(string path)
    {
        if (path == BinPath && !demo && BinIcon(full) is Image bin)
        {
            binImage = new(bin);
            return bin;
        }
        if (path == BinPath)
            return new TextBlock { Text = "\uE74D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 31, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1 } };
        if (!demo)
        {
            icons.TryGetValue(path, out var cached);
            var icon = new Image { Width = iconSize, Height = iconSize, Source = cached };
            icon.Loaded += async (_, _) =>
            {
                var reader = await ShellReader.Value;
                var source = await reader.InvokeAsync(() => ReadIcon(path));
                if (!icon.IsLoaded) return;
                if (source != null)
                {
                    icon.Source = icons[path] = source;
                    QueueIconSave();
                }
                if (SupportsPreview(path)) LoadPreview(icon, path);
            };
            return icon;
        }
        else
        {
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M1,6 Q1,3 4,3 H14 L18,7 H34 Q37,7 37,10 V28 Q37,31 34,31 H4 Q1,31 1,28 Z"),
                Fill = new LinearGradientBrush(Paint("#FFE09C").Color, Paint("#F9AE34").Color, 90)
            };
            var mark = new TextBlock
            {
                Text = path switch { "Pictures" => "\uEB9F", "Music" => "\uE8D6", "Downloads" => "\uE896", _ => "\uE821" },
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                Foreground = Paint("#86530E"),
                FontSize = 14,
                Margin = new Thickness(12, 12, 0, 0)
            };
            return new Grid { Width = 38, Height = 32, Children = { icon, mark } };
        }
    }

    static string[] Paths() => demo ? [BinPath, "Projects", "Pictures", "Music", "Downloads"] :
        Folders.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFileSystemEntries(folder, "*",
            new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }))
            .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).Prepend(BinPath).ToArray();

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point cursor);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    static ContextMenu Menu(params (string, Action)[] items)
    {
        var menu = FileActions.Menu(items);
        // A click in the already active app does not deactivate the non-activating desktop.
        var outside = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        outside.Tick += (_, _) =>
        {
            if ((GetAsyncKeyState(1) >= 0 && GetAsyncKeyState(2) >= 0) || !GetCursorPos(out var p)) return;
            var hit = WindowFromPoint(((long)p.Y << 32) | (uint)p.X);
            if (GetWindowThreadProcessId(hit, out uint pid) != 0 && pid != Environment.ProcessId) menu.IsOpen = false;
        };
        menu.Opened += (_, _) => outside.Start();
        menu.Closed += (_, _) => outside.Stop();
        return menu;
    }

    static void NewFolder()
    {
        var name = T("New folder", "Nowy folder");
        var path = Path.Combine(Folders[0], name);
        for (int i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(Folders[0], $"{name} ({i})");
        Directory.CreateDirectory(path);
        Open(path);
    }

    static void Tick()
    {
        var now = demo ? new DateTime(2026, 6, 12, 10, 24, 0) : DateTime.Now;
        Time.Text = now.ToString("HH:mm");
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        try { culture = System.Globalization.CultureInfo.GetCultureInfo(Language == "en" ? "en-US" : Language); }
        catch (System.Globalization.CultureNotFoundException) { }
        Date.Text = now.ToString(Language == "en" ? "dddd, MMMM d" : "dddd, d MMMM", culture);
    }

    static void PlaceClock(Grid root, Border clock, double top)
    {
        var anchor = new Border { Margin = new Thickness(0, top, 30, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
        clock.Measure(new Size(400, 200));
        anchor.Width = clock.DesiredSize.Width;
        anchor.Height = clock.DesiredSize.Height;
        root.Children.Add(anchor);
        anchor.Loaded += (_, _) =>
        {
            var owner = Window.GetWindow(anchor);
            if (owner == null) return;
            var overlay = new Window
            {
                Owner = owner,
                Title = "Smooth Clock",
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Width = anchor.Width,
                Height = anchor.Height,
                Content = clock,
                IsHitTestVisible = false
            };
            void Move(object? sender, EventArgs e)
            {
                if (!anchor.IsLoaded || !owner.IsVisible) return;
                var p = anchor.PointToScreen(new Point());
                var units = PresentationSource.FromVisual(owner).CompositionTarget.TransformFromDevice.Transform(p);
                overlay.Left = units.X;
                overlay.Top = units.Y;
            }
            Connect(overlay);
            Move(null, EventArgs.Empty);
            owner.LocationChanged += Move;
            owner.SizeChanged += Move;
            overlay.Closed += (_, _) => { owner.LocationChanged -= Move; owner.SizeChanged -= Move; };
            anchor.Unloaded += (_, _) => { if (overlay.IsVisible) overlay.Close(); };
            overlay.Show();
            Reveal(clock);
        };
    }

    static Grid Content(bool primary, string display = "")
    {
        var prefs = Preview ? new Preferences() : Read();
        iconSize = prefs.IconSize is 24 or 48 ? prefs.IconSize : 32;
        Theme(prefs, Preview);
        var margin = IconMargin(Preview ? [] : Look());
        var root = new Grid { Background = new LinearGradientBrush(Color.FromRgb(25, 41, 57), Color.FromRgb(31, 83, 78), 40) };
        if (demo && !Preview)
        {
            // A sample wallpaper makes the lens edge visible without reading the user's files.
            root.Background = new LinearGradientBrush(Paint("#151D51").Color, Paint("#057B85").Color, 32);
            var ribbons = new Canvas { Width = 1200, Height = 800 };
            void Ribbon(string path, Brush color, double width) => ribbons.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(path),
                Stroke = color,
                StrokeThickness = width
            });
            Ribbon("M -80,585 C 410,1050 644,-150 1400,225", new LinearGradientBrush(Paint("#274ED5").Color, Paint("#6741B3").Color, 18), 232);
            Ribbon("M -80,490 C 410,955 644,-245 1400,130", Paint("#778EFF"), 18);
            Ribbon("M -80,470 C 410,935 644,-265 1400,110", Paint("#C6E2FF"), 5);
            Ribbon("M -80,185 C 530,110 580,980 1350,532", Paint("#8067EBCE"), 40);
            Ribbon("M -80,163 C 530,88 580,958 1350,510", Paint("#B7FFF3"), 4);
            root.Children.Add(new Viewbox { Child = ribbons, Stretch = Stretch.Fill, ClipToBounds = true, IsHitTestVisible = false });
        }
        if (!demo)
        {
            string? wall = null;
            try { wall = Wallpaper(display); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (File.Exists(wall))
            {
                try { root.Background = new ImageBrush(new BitmapImage(new Uri(wall))) { Stretch = Stretch.UniformToFill }; }
                catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException) { }
            }
            DropFiles(root);
            // Build the background menu after the first frame, or immediately on an early right-click.
            void PrepareMenu()
            {
                if (root.IsLoaded) root.ContextMenu ??= DesktopMenu(root, display, margin, prefs);
            }
            root.PreviewMouseRightButtonDown += (_, _) => PrepareMenu();
            root.Loaded += (_, _) => root.Dispatcher.InvokeAsync(PrepareMenu, DispatcherPriority.Background);
        }
        if (prefs.Icons) root.Children.Add(IconGrid(margin, root, display, primary && prefs.Clock));
        if (!primary) return root;
        if (prefs.Clock)
        {
            var stack = new StackPanel();
            if (Time.Parent is Panel old) old.Children.Clear();
            Time.FontSize = 40;
            Time.FontWeight = FontWeights.SemiBold;
            Time.Foreground = Ink;
            Date.Foreground = Sub;
            Date.FontSize = 15;
            Tick();
            stack.Children.Add(Time);
            stack.Children.Add(Date);
            var clock = Island(stack);
            double top = margin.Top + 12;
            if (Glass && !Preview) { PlaceClock(root, clock, top); return root; }
            clock.Margin = new Thickness(0, top, 30, 0);
            clock.VerticalAlignment = VerticalAlignment.Top;
            clock.HorizontalAlignment = HorizontalAlignment.Right;
            root.Children.Add(clock);
            Reveal(clock);
        }
        return root;
    }

    static void Screens()
    {
        foreach (var w in Windows) w.Close();
        Windows.Clear();
        ScreensOnline.Clear();
        var screens = new System.Collections.Generic.List<(string name, Area rect)>();
        EnumDisplayMonitors(0, 0, (nint display, nint dc, ref Area rect, nint data) =>
        {
            DisplayInfo info = new() { Size = Marshal.SizeOf<DisplayInfo>() };
            string name = rect.Left == 0 && rect.Top == 0 ? "" : GetMonitorInfoW(display, ref info) ? info.Name : display.ToString();
            ScreensOnline.Add(name);
            screens.Add((name, rect));
            return true;
        }, 0);
        foreach (var (name, rect) in screens)
        {
            bool primary = name.Length == 0;
            var w = new Window
            {
                Title = "Smooth Desktop",
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                ResizeMode = ResizeMode.NoResize,
                Content = Content(primary, name)
            };
            Windows.Add(w);
            var handle = new WindowInteropHelper(w).EnsureHandle();
            var source = HwndSource.FromHwnd(handle)!;
            // Keep the static wallpaper drawable while D3D is unavailable. The clock uses a separate GPU window.
            source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            source.AddHook((nint h, int msg, nint wp, nint lp, ref bool handled) =>
            {
                if (msg == 0x21) { handled = true; return 3; } // MA_NOACTIVATE
                if (msg is 0x201 or 0x204) // MA_NOACTIVATE suppresses the bar's normal focus-loss notification.
                {
                    var bar = FindWindow("SmoothShellHost", BarHome);
                    if (bar != 0) PostMessageW(bar, 0x8376, 0, 0);
                }
                if (msg == 0x46 && lp != 0) Marshal.WriteIntPtr(lp, IntPtr.Size, DesktopOrder(h));
                return 0;
            });
            w.Show();
            // A desktop covering the monitor must never win activation or count as a full-screen application.
            SetWindowLongW(handle, -20, GetWindowLongW(handle, -20) | 0x08000080); // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            SetWindowPos(handle, 1, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, 0x10);
            Watch(w, () => w.Content = Content(primary, name));
            w.Tag = name;
        }
    }

    [STAThread]
    static int Main(string[] args) => Guard(args, () =>
    {
        if (args is ["--export-explorer"]) { ExportExplorer(); return; }
        demo = args is not ["--session"];
        if (demo)
        {
            Theme(new(), args.Contains("--preview") || args.Contains("--self-test"));
            var view = Content(true);
            if (args is ["--preview", var path]) Snapshot(view, path, 780, 490);
            else if (args is ["--self-test"])
            {
                Check(view.Children.Count == 2 && Time.Text == "10:24");
                CheckPositions();
                Check(IsDropTarget(BinPath) && IsDropTarget("App.LNK") && IsDropTarget("app.exe") && !IsDropTarget("image.png"));
                string[] files = [@"C:\Test folder\a.wav", @"C:\Test folder\b.wav"];
                Check(ApplicationDrop(@"C:\Tools\Player.exe", files).ArgumentList.SequenceEqual(files));
                CheckExplorerImport();
                CheckPreviews();
                Check(BinState().HasValue && BinIcon(false) != null && BinIcon(true) != null);
                var reader = ShellReader.Value.GetAwaiter().GetResult();
                var testIcon = reader.Invoke(() => ReadIcon(Environment.ProcessPath!));
                Check(testIcon is { IsFrozen: true });
                CheckIconCache(testIcon!);
                var request = RecycleRequest([Environment.ProcessPath!]);
                Check(request.Action == 3 && request.Flags == 0x4050 && request.Sources.EndsWith("\0\0", StringComparison.Ordinal));
                try { RecycleRequest([@"C:\*.txt"]); Check(false); } catch (IOException) { }
                var desktop = DesktopMenu(view, "", default, new(DesktopCommands: [new("Example", Environment.ProcessPath!)]));
                Check(desktop.Items.OfType<MenuItem>().Count(i => i.HasItems) == 6);
                Check(desktop.Items.OfType<MenuItem>().All(i => i.Header is StackPanel));
                Check(desktop.Items.OfType<MenuItem>().Single(i => System.Windows.Automation.AutomationProperties.GetName(i) == "My commands").Items.Count == 2);
                var group = (MenuItem)desktop.Items[0];
                group.ApplyTemplate();
                Check(group.Template.FindName("PART_Popup", group) is System.Windows.Controls.Primitives.Popup);
                var menuSize = new Size(280, 450);
                Check(MenuMotion(new Point(17, 81), menuSize) == 0);
                Visual.Duration = 215;
                Check(MenuMotion(new Point(-40, -8), menuSize) == (2 << 29));
                Check(MenuMotion(new Point(320, 510), menuSize) == ((2 << 29) | (63 << 23) | (63 << 17)));
                Visual.Duration = 0;
                Check(FileActions.NativeMenu(null, ["shell:Desktop"], true));
                Check(FileActions.NativeMenu(null, [Environment.ProcessPath!], verb: "properties"));
                Check(!FileActions.NativeMenu(null, [Environment.ProcessPath!], verb: "missing-action"));
                var testMenu = Menu();
                FileMenu(testMenu, view, [Environment.ProcessPath!]);
                var quick = (System.Windows.Controls.Primitives.UniformGrid)((MenuItem)testMenu.Items[0]).Header;
                Check(quick.Children.OfType<Button>().Select(System.Windows.Automation.AutomationProperties.GetName)
                    .SequenceEqual(["Cut", "Copy", "Rename", "Share", "Delete"]));
                FileMenu(testMenu, view, files);
                Check(((System.Windows.Controls.Primitives.UniformGrid)((MenuItem)testMenu.Items[0]).Header).Children[2].IsEnabled == false);
                foreach (bool cut in new[] { false, true })
                {
                    var data = FileClipboard(files, cut);
                    Check(data.GetData(DataFormats.FileDrop) is string[] sources && sources.SequenceEqual(files));
                    Check(data.GetData("Preferred DropEffect") is MemoryStream effect && effect.ToArray()[0] == (cut ? 2 : 1));
                }
                var icons = (Canvas)((ScrollViewer)view.Children[0]).Content;
                Check(icons.Children.OfType<Border>().Count(b => b.Child is Button && b.Background == Brushes.Transparent) == 5);
                Check(icons.Children.OfType<Border>().Single(b => b.Tag is BinPath).Child is Button { ToolTip: "Recycle Bin" });
                var tile = icons.Children.OfType<Border>().First(b => b.Tag is "Pictures");
                var label = (TextBlock)((StackPanel)((Button)tile.Child).Content).Children[1];
                view.Measure(new Size(780, 490));
                view.Arrange(new Rect(0, 0, 780, 490));
                view.UpdateLayout();
                Check(Math.Abs(label.ActualWidth - (CellWidth - 8)) < 0.01);
                label.Text = "Nextcloud\nOffice";
                tile.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent });
                Check(tile.Background is ImageBrush { ImageSource: BitmapSource { PixelWidth: 195 }, Viewbox.Width: > 0 and < 1 });
                Check(tile.Effect == null && label.Effect is System.Windows.Media.Effects.DropShadowEffect);
                label.Text = new string('W', 110) + ".png";
                LabelHeight(tile, true, 600, 700);
                Check(tile.Background is ImageBrush);
                Check(tile.DesiredSize.Height > CellHeight && Canvas.GetTop(tile) + tile.DesiredSize.Height <= 700.01 && label.TextTrimming == TextTrimming.None);
                LabelHeight(tile, false, 600, 700);
                Check(tile.Height == CellHeight && Canvas.GetTop(tile) == 600 && label.MaxHeight == 36);
                var menu = Menu(("Open", () => { }));
                menu.ApplyTemplate();
                Check(menu.Template.FindName("Surface", menu) is Border { CornerRadius.TopLeft: 17 });
                var item = (MenuItem)menu.Items[0];
                item.ApplyTemplate();
                Check(item.Template.FindName("Row", item) is Border { Child: ContentPresenter { Content: "Open" } });
            }
            else
            {
                var sample = new Window { Title = "Smooth Desktop", Width = 1260, Height = 870, Content = view, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                sample.SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(sample)).CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                Watch(sample, () => sample.Content = Content(true));
                new Application().Run(sample);
            }
            return;
        }
        using var stop = EventWaitHandle.OpenExisting(@"Local\SmoothShell.Restore");
        EventWaitHandle.TryOpenExisting(@"Local\SmoothShell.Reload", out var signal);
        using var reload = signal;
        using var pulse = EventWaitHandle.OpenExisting(@"Local\SmoothShell.DesktopReady");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { ImportOnce(PendingLayout, Locations); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Console.Error.WriteLine(ex.Message); }
        if (Read().Icons) ReadIcons(IconFile, icons);
        int cachedIcons = icons.Count;
        saveIcons.Tick += async (_, _) =>
        {
            saveIcons.Stop();
            var snapshot = icons.ToArray();
            var worker = await ShellReader.Value;
            await worker.InvokeAsync(() => WriteIcons(IconFile, snapshot), DispatcherPriority.Background);
        };
        Screens();
        void FirstFrame(object? sender, EventArgs e)
        {
            ((Window)sender!).ContentRendered -= FirstFrame;
            pulse.Set();
            try
            {
                using var process = Process.GetCurrentProcess();
                var start = process.StartTime.ToUniversalTime();
                var elapsed = DateTime.UtcNow - start;
                Directory.CreateDirectory(Home);
                File.WriteAllText(Path.Combine(Home, "desktop-startup.log"),
                    $"start={start:O} first_frame_ms={elapsed.TotalMilliseconds:F0} displays={ScreensOnline.Count} cached_icons={cachedIcons}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        }
        if (Windows.FirstOrDefault(w => w.Tag is "") is { } primary) primary.ContentRendered += FirstFrame;
        UpdateBin();
        int binTicks = 0;
        var wallpaperStamp = File.GetLastWriteTimeUtc(WallpaperFile(""));
        nint nativeDesktop = 0;
        var filesChanged = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        int pending = 0;
        void QueueIcons(object sender, EventArgs e)
        {
            if (Interlocked.Exchange(ref pending, 1) == 0) app.Dispatcher.InvokeAsync(filesChanged.Start);
        }
        filesChanged.Tick += (_, _) =>
        {
            if (dragged != null || Mouse.Captured != null || Windows.Any(w => (w.Content as Grid)?.ContextMenu?.IsOpen == true)) return;
            filesChanged.Stop();
            Interlocked.Exchange(ref pending, 0);
            try
            {
                foreach (var w in Windows)
                    if (w.Tag is string name && w.Content is Grid root && root.Children.OfType<ScrollViewer>().FirstOrDefault() is { Tag: bool clock } grid)
                    {
                        var next = IconGrid(grid.Margin, root, name, clock);
                        int index = root.Children.IndexOf(grid);
                        root.Children.RemoveAt(index);
                        root.Children.Insert(index, next);
                        next.ScrollToHorizontalOffset(grid.HorizontalOffset);
                    }
                UpdateBin();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refresh = true; }
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => app.Dispatcher.InvokeAsync(Screens);
        foreach (var folder in Folders.Where(Directory.Exists))
        {
            var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes };
            watcher.Created += QueueIcons;
            watcher.Deleted += QueueIcons;
            watcher.Renamed += QueueIcons;
            watcher.Changed += QueueIcons;
            watcher.Error += QueueIcons;
            watcher.EnableRaisingEvents = true;
            Watchers.Add(watcher);
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (stop.WaitOne(0) || (reload?.WaitOne(0) == true && !ComponentDispatcher.IsThreadModal &&
                dragged == null && Mouse.Captured == null)) { app.Shutdown(); return; }
            if (Windows.Any(w => w.IsVisible)) pulse.Set();
            var shell = GetShellWindow();
            if (shell != nativeDesktop && (shell == 0 || ExplorerList() != 0))
            {
                nativeDesktop = shell;
                foreach (var w in Windows) SetWindowPos(new WindowInteropHelper(w).Handle, 1, 0, 0, 0, 0, 0x13);
            }
            Tick();
            var stamp = File.GetLastWriteTimeUtc(WallpaperFile(""));
            if (stamp != wallpaperStamp) { wallpaperStamp = stamp; refresh = true; }
            if (++binTicks % 4 == 0) UpdateBin();
            if (!refresh || dragged != null) return;
            refresh = false;
            try { foreach (var w in Windows) if (w.Tag is string name) w.Content = Content(name.Length == 0, name); } catch (IOException) { refresh = true; }
        };
        timer.Start();
        app.Run();
    });
}
