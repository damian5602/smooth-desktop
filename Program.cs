using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using Microsoft.Win32;

namespace Smooth;

class Desktop
{
    [StructLayout(LayoutKind.Sequential)] struct Area { public int Left, Top, Right, Bottom; }
    delegate bool Monitor(nint display, nint dc, ref Area rect, nint data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, Monitor callback, nint data);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint order, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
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

    static UIElement Icon(string path)
    {
        if (!demo && SHGetFileInfo(path, 0, out Info info, (uint)Marshal.SizeOf<Info>(), 0x100) != 0 && info.Icon != 0)
        {
            try
            {
                return new Image
                {
                    Width = 32,
                    Height = 32,
                    Source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions())
                };
            }
            finally { DestroyIcon(info.Icon); }
        }
        return new TextBlock
        {
            Text = "\uE8B7",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 31,
            Foreground = Accent,
            HorizontalAlignment = HorizontalAlignment.Center
        };
    }

    static string[] Paths() => demo ? ["Projects", "Pictures", "Music", "Downloads"] :
        Folders.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFileSystemEntries(folder, "*",
            new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }))
            .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToArray();

    static ContextMenu Menu(params (string, Action)[] items)
    {
        var menu = new ContextMenu { Background = Paint(Light ? "#F4F6FA" : "#23262B"), Foreground = Ink };
        foreach (var (title, action) in items)
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) => { try { action(); } catch (Exception e) { MessageBox.Show(e.Message, "Smooth"); } };
            menu.Items.Add(item);
        }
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
        Date.Text = now.ToString("dddd, MMMM d", System.Globalization.CultureInfo.GetCultureInfo(Polish ? "pl-PL" : "en-US"));
    }

    static Grid Content(bool primary)
    {
        var prefs = Preview ? new Preferences() : Read();
        Theme(prefs, Preview);
        var root = new Grid { Background = new LinearGradientBrush(Color.FromRgb(25, 41, 57), Color.FromRgb(31, 83, 78), 40) };
        if (!demo)
        {
            var wall = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "Wallpaper", null) as string;
            if (File.Exists(wall))
            {
                try { root.Background = new ImageBrush(new BitmapImage(new Uri(wall))) { Stretch = Stretch.UniformToFill }; }
                catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException) { }
            }
            root.ContextMenu = Menu((T("New folder", "Nowy folder"), NewFolder), (T("Refresh", "Odśwież"), () => refresh = true),
                ("Smooth Shell", () => Launch(Module("Shell"))), (T("Open desktop folder", "Otwórz folder pulpitu"), () => Open(Folders[0])));
        }
        if (!primary) return root;
        if (prefs.Icons)
        {
            var icons = new WrapPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 56, prefs.Clock ? 220 : 12, 60), ItemWidth = 108, ItemHeight = 93 };
            foreach (var path in Paths())
            {
                string name = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
                var tile = new StackPanel { Width = 74 };
                tile.Children.Add(Icon(path));
                var text = Label(name, 13, Brushes.White, true);
                text.TextAlignment = TextAlignment.Center;
                text.Margin = new Thickness(0, 6, 0, 0);
                tile.Children.Add(text);
                var btn = ActionButton(name, () => { if (!demo) Open(path); });
                btn.Content = tile;
                btn.ToolTip = name;
                btn.Background = Paint("#46000000");
                System.Windows.Automation.AutomationProperties.SetName(btn, name);
                if (!demo) btn.ContextMenu = Menu((T("Open", "Otwórz"), () => Open(path)),
                    (T("Open location", "Otwórz lokalizację"), () => Open(Path.GetDirectoryName(path)!)));
                icons.Children.Add(btn);
            }
            root.Children.Add(new ScrollViewer
            {
                Content = icons,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            });
        }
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
            clock.Margin = new Thickness(0, 70, 30, 0);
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
        EnumDisplayMonitors(0, 0, (nint display, nint dc, ref Area rect, nint data) =>
        {
            bool primary = rect.Left == 0 && rect.Top == 0;
            var w = new Window
            {
                Title = "Smooth Desktop",
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                ResizeMode = ResizeMode.NoResize,
                Content = Content(primary)
            };
            Windows.Add(w);
            var handle = new WindowInteropHelper(w).EnsureHandle();
            HwndSource.FromHwnd(handle)!.AddHook((nint h, int msg, nint wp, nint lp, ref bool handled) =>
            {
                if (msg == 0x21) { handled = true; return 3; } // MA_NOACTIVATE
                if (msg == 0x46 && lp != 0) Marshal.WriteIntPtr(lp, IntPtr.Size, 1); // HWND_BOTTOM
                return 0;
            });
            w.Show();
            SetWindowPos(handle, 1, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, 0x10);
            Watch(w, () => w.Content = Content(primary));
            return true;
        }, 0);
    }

    [STAThread]
    static int Main(string[] args) => Guard(args, () =>
    {
        demo = args is not ["--session"];
        if (demo)
        {
            Theme(new(), args.Contains("--preview") || args.Contains("--self-test"));
            var view = Content(true);
            if (args is ["--preview", var path]) Snapshot(view, path, 780, 490);
            else if (args is ["--self-test"]) Check(view.Children.Count == 2 && Time.Text == "10:24");
            else
            {
                var sample = new Window { Title = "Smooth Desktop", Width = 800, Height = 540, Content = view };
                Watch(sample, () => sample.Content = Content(true));
                new Application().Run(sample);
            }
            return;
        }
        using var stop = EventWaitHandle.OpenExisting(@"Local\SmoothShell.Restore");
        using var pulse = EventWaitHandle.OpenExisting(@"Local\SmoothShell.DesktopReady");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Screens();
        SystemEvents.DisplaySettingsChanged += (_, _) => app.Dispatcher.InvokeAsync(Screens);
        foreach (var folder in Folders.Where(Directory.Exists))
        {
            var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            watcher.Created += (_, _) => refresh = true;
            watcher.Deleted += (_, _) => refresh = true;
            watcher.Renamed += (_, _) => refresh = true;
            watcher.EnableRaisingEvents = true;
            Watchers.Add(watcher);
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (stop.WaitOne(0)) { app.Shutdown(); return; }
            if (Windows.Any(w => w.IsVisible)) pulse.Set();
            Tick();
            if (!refresh) return;
            refresh = false;
            try { Screens(); } catch (IOException) { refresh = true; }
        };
        timer.Start();
        app.Run();
    });
}
