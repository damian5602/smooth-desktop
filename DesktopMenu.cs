using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Smooth;

partial class Desktop
{
    [StructLayout(LayoutKind.Sequential)]
    struct BinInfo { public int Size; public long Bytes, Count; }
    [DllImport("shell32.dll")] static extern int SHQueryRecycleBinW(nint root, ref BinInfo info);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StockIcon
    {
        public int Size;
        public nint Icon;
        public int Index, IconIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
    }
    [DllImport("shell32.dll")] static extern int SHGetStockIconInfo(int id, int flags, ref StockIcon info);
    [DllImport("shell32.dll")] static extern int SHEmptyRecycleBinW(nint owner, nint root, uint flags);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOperation
    {
        public nint Owner;
        public uint Action;
        public string Sources;
        public nint Destination;
        public ushort Flags;
        public int Aborted;
        public nint Mappings, Title;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref FileOperation operation);
    static FileOperation RecycleRequest(string[] paths)
    {
        if (paths.Length == 0 || paths.Any(path => !Path.IsPathFullyQualified(path) || path.IndexOfAny(['\0', '*', '?']) >= 0 ||
            Path.GetPathRoot(path) == path || (!File.Exists(path) && !Directory.Exists(path)))) throw new IOException("Invalid drop");
        // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING keeps permanent deletion warnings.
        return new FileOperation { Action = 3, Sources = string.Join('\0', paths) + "\0\0", Flags = 0x4050 };
    }

    static void RecycleDrop(string[] paths, bool confirm)
    {
        var operation = RecycleRequest(paths);
        if (confirm && MessageBox.Show(T("Move to Recycle Bin?", "Przenieść do Kosza?") + "\n" +
            (paths.Length == 1 ? paths[0] : T("Items: ", "Liczba elementów: ") + paths.Length), "Smooth",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        int result = SHFileOperationW(ref operation);
        if (operation.Aborted == 0 && result != 0) throw new IOException($"Windows · 0x{result:X}");
    }
    static bool full, querying;
    static WeakReference<Image>? binImage;
    static int iconSize = 32;

    static bool? BinState()
    {
        BinInfo info = new() { Size = Marshal.SizeOf<BinInfo>() };
        return SHQueryRecycleBinW(0, ref info) == 0 ? info.Count > 0 : null;
    }

    static async void UpdateBin()
    {
        if (querying) return;
        querying = true;
        try
        {
            var state = await System.Threading.Tasks.Task.Run(BinState);
            if (state.HasValue && state != full)
            {
                full = state.Value;
                if (binImage?.TryGetTarget(out var icon) == true && BinIcon(full) is Image updated)
                    icon.Source = updated.Source;
            }
        }
        finally { querying = false; }
    }

    static Image? BinIcon(bool filled)
    {
        StockIcon info = new() { Size = Marshal.SizeOf<StockIcon>() };
        if (SHGetStockIconInfo(filled ? 32 : 31, 0x100, ref info) != 0 || info.Icon == 0) return null;
        try { return new Image { Width = iconSize, Height = iconSize, Source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()) }; }
        finally { DestroyIcon(info.Icon); }
    }

    static TextBlock Glyph(string glyph) => new()
    {
        Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = 16, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    static MenuItem Item(string glyph, string name, Action action) => FileActions.MenuEntry(name, Glyph(glyph), action);
    static MenuItem Group(string glyph, string name, params MenuItem[] items)
    {
        var group = FileActions.MenuEntry(name, Glyph(glyph));
        foreach (var item in items) group.Items.Add(item);
        group.MouseEnter += (_, _) =>
        {
            if (group.HasItems && group.IsEnabled && group.IsVisible && !group.IsSubmenuOpen)
                group.IsSubmenuOpen = true;
        };
        return group;
    }

    static ContextMenu BinMenu(FrameworkElement tile)
    {
        var menu = Menu();
        menu.Items.Add(Item("\uE8E5", T("Open", "Otwórz"), FileActions.Bin));
        var empty = Item("\uE74D", T("Empty Recycle Bin", "Opróżnij Kosz"), () =>
        {
            int result = SHEmptyRecycleBinW(new WindowInteropHelper(Window.GetWindow(tile)).Handle, 0, 0);
            if (result != unchecked((int)0x800704C7)) Marshal.ThrowExceptionForHR(result);
            UpdateBin();
        });
        menu.Items.Add(empty);
        var check = Glyph("");
        var confirm = FileActions.MenuEntry(T("Confirm drops into the Recycle Bin", "Potwierdzaj upuszczanie do Kosza"), check, () =>
        {
            var prefs = Read();
            Save(prefs with { ConfirmRecycleDrop = !prefs.ConfirmRecycleDrop });
        });
        menu.Items.Add(confirm);
        menu.Opened += (_, _) =>
        {
            empty.IsEnabled = full;
            check.Text = demo || Read().ConfirmRecycleDrop ? "\uE73E" : "\uE739";
        };
        return menu;
    }

    static DataObject FileClipboard(string[] paths, bool cut)
    {
        var data = new DataObject(DataFormats.FileDrop, paths);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 1)));
        return data;
    }

    static Separator Divider()
    {
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(Border.BackgroundProperty, Paint(Light ? "#22000000" : "#26FFFFFF"));
        return new Separator { Template = new ControlTemplate(typeof(Separator)) { VisualTree = line }, Height = 1, Margin = new Thickness(9, 4, 9, 4) };
    }

    static void FileMenu(ContextMenu menu, FrameworkElement tile, string[] paths)
    {
        menu.Items.Clear();
        var owner = Window.GetWindow(tile);
        System.Drawing.Point? anchor = null;
        if (PresentationSource.FromVisual(tile) != null)
        {
            var point = tile.PointToScreen(new Point(tile.ActualWidth / 2, CellHeight / 3.0));
            anchor = new((int)Math.Round(point.X), (int)Math.Round(point.Y));
        }
        var path = paths[0];
        bool single = paths.Length == 1;
        void Native(string? verb = null)
        {
            if (!FileActions.NativeMenu(owner, paths, verb: verb, anchor: anchor) &&
                (verb == null || !FileActions.NativeMenu(owner, paths, anchor: anchor)))
                throw new IOException(T("Windows menu unavailable", "Menu Windows niedostępne"));
        }
        var quick = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        void Shortcut(string glyph, string title, Action run, bool enabled = true)
        {
            var button = ActionButton(title, () => { menu.IsOpen = false; FileActions.Try(run); }, bare: true);
            button.IsEnabled = enabled;
            button.Opacity = enabled ? 1 : 0.45;
            button.ToolTip = title;
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            var icon = Glyph(glyph);
            icon.Foreground = Light ? Sub : Accent;
            icon.Margin = new Thickness(0, 0, 0, 6);
            var label = Label(title, 12);
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.Wrap;
            label.MaxWidth = 66;
            button.Margin = new Thickness(0);
            button.Padding = new Thickness(4, 7, 4, 7);
            button.VerticalContentAlignment = VerticalAlignment.Top;
            button.Content = new StackPanel { Children = { icon, label } };
            button.MouseEnter += (_, _) => button.Background = Card;
            quick.Children.Add(button);
        }
        Shortcut("\uE8C6", T("Cut", "Wytnij"), () => Clipboard.SetDataObject(FileClipboard(paths, true), true));
        Shortcut("\uE8C8", T("Copy", "Kopiuj"), () => Clipboard.SetDataObject(FileClipboard(paths, false), true));
        Shortcut("\uE8AC", T("Rename", "Zmień nazwę"), () =>
        {
            var name = FileActions.Ask(owner, T("Rename", "Zmień nazwę"), Path.GetFileName(path));
            if (name != null) FileActions.Rename(Path.GetDirectoryName(path)!, path, name);
        }, single);
        Shortcut("\uE72D", T("Share", "Udostępnij"), () => Native("Windows.ModernShare"), paths.All(File.Exists));
        Shortcut("\uE74D", T("Delete", "Usuń"), () => RecycleDrop(paths, true));
        menu.Items.Add(new MenuItem { Header = quick, Template = FileActions.Row(false), StaysOpenOnClick = true, Focusable = false });
        menu.Items.Add(Divider());
        menu.Items.Add(Item("\uE8E5", T("Open", "Otwórz"), () => { foreach (var file in paths) Open(file); }));
        menu.Items.Add(Item("\uE8C8", T("Copy as path", "Kopiuj jako ścieżkę"), () =>
            Clipboard.SetText(string.Join(Environment.NewLine, paths.Select(p => "\"" + p + "\"")))));
        menu.Items.Add(Item("\uE946", T("Properties", "Właściwości"), () => Native("properties")));
        menu.Items.Add(Divider());
        menu.Items.Add(Item("\uE712", T("Show more options", "Pokaż więcej opcji"), () => Native()));
    }

    static void Paste()
    {
        var data = Clipboard.GetDataObject();
        if (data?.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        bool move = data.GetData("Preferred DropEffect") is MemoryStream s && s.ToArray() is [2, 0, 0, 0, ..];
        FileActions.Transfer(paths, Folders[0], move);
        refresh = true;
    }

    static ContextMenu DesktopMenu(Grid root, string display, Thickness margin, Preferences prefs)
    {
        void Set(Func<Preferences, Preferences> change) { Save(change(Read())); refresh = true; }
        void Arrange(string key) => ArrangeIcons(display, (int)((root.ActualHeight - margin.Top - margin.Bottom) / CellHeight), key);
        string Mark(bool active) => active ? "\uE73E" : "\uE739";
        void NewFile(string initial, bool zip)
        {
            var name = FileActions.Ask(Window.GetWindow(root), T("New", "Nowy"), initial);
            if (name == null) return;
            if (!FileActions.ValidName(name)) throw new ArgumentException(T("Invalid name.", "Nieprawidłowa nazwa."));
            using var stream = File.Open(Path.Combine(Folders[0], name), FileMode.CreateNew);
            if (zip) new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create).Dispose();
        }
        void More()
        {
            var owner = Window.GetWindow(root);
            if (!FileActions.NativeMenu(owner, ["shell:Desktop"], true) && !FileActions.NativeMenu(owner, [Folders[0]], true))
                throw new IOException(T("Windows menu unavailable", "Menu Windows niedostępne"));
        }
        var menu = Menu();
        root.ContextMenuOpening += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || e.OriginalSource is not System.Windows.Media.Visual source) return;
            for (DependencyObject? node = source; node != null && node != root; node = VisualTreeHelper.GetParent(node))
                if (node is FrameworkElement { ContextMenu: not null }) return;
            e.Handled = true;
            FileActions.Try(More);
        };
        void Add(MenuItem item) => menu.Items.Add(item);
        void Divide() => menu.Items.Add(Divider());
        Add(Group("\uE8A9", T("View", "Widok"),
            Item(Mark(iconSize == 48), T("Large icons", "Duże ikony"), () => Set(p => p with { IconSize = 48 })),
            Item(Mark(iconSize == 32), T("Medium icons", "Średnie ikony"), () => Set(p => p with { IconSize = 32 })),
            Item(Mark(iconSize == 24), T("Small icons", "Małe ikony"), () => Set(p => p with { IconSize = 24 })),
            Item(Mark(prefs.Icons), T("Show desktop icons", "Pokaż ikony pulpitu"), () => Set(p => p with { Icons = !p.Icons })),
            Item(Mark(prefs.Clock), T("Show clock", "Pokaż zegar"), () => Set(p => p with { Clock = !p.Clock }))));
        Add(Group("\uE8CB", T("Sort by", "Sortuj według"),
            Item("\uE8D2", T("Name", "Nazwa"), () => Arrange("name")),
            Item("\uE9D9", T("Size", "Rozmiar"), () => Arrange("size")),
            Item("\uE8A5", T("Item type", "Typ elementu"), () => Arrange("type")),
            Item("\uE823", T("Date modified", "Data modyfikacji"), () => Arrange("date"))));
        Add(Item("\uE72C", T("Refresh", "Odśwież"), () => refresh = true));
        Divide();
        var paste = Item("\uE77F", T("Paste", "Wklej"), Paste);
        Add(paste);
        menu.Opened += (_, _) => { try { paste.IsEnabled = Clipboard.ContainsFileDropList(); } catch (COMException) { paste.IsEnabled = false; } };
        Add(Item("\uE8C8", T("Copy desktop path", "Kopiuj ścieżkę pulpitu"), () => Clipboard.SetText(Folders[0])));
        Add(Group("\uE710", T("New", "Nowy"),
            Item("\uE8F4", T("Folder", "Folder"), NewFolder),
            Item("\uE8A5", T("Text document", "Dokument tekstowy"), () => NewFile(T("New text document", "Nowy dokument tekstowy") + ".txt", false)),
            Item("\uF012", T("Compressed folder", "Folder skompresowany"), () => NewFile(T("Archive", "Archiwum") + ".zip", true))));
        Divide();
        var commands = Group("\uE945", T("My commands", "Moje polecenia"));
        foreach (var command in prefs.DesktopCommands ?? [])
        {
            if (command == null || string.IsNullOrWhiteSpace(command.Name)) continue;
            UIElement icon = Glyph("\uE756");
            bool available = false;
            try
            {
                string exe = command.StartInfo().FileName;
                available = true;
                if (!demo && Icon(exe) is Image image) { image.Width = image.Height = 17; icon = image; }
            }
            catch (ArgumentException) { }
            var item = FileActions.MenuEntry(command.Name, icon, () => Process.Start(command.StartInfo())?.Dispose());
            item.IsEnabled = available;
            item.ToolTip = command.Program;
            commands.Items.Add(item);
        }
        commands.Items.Add(Item("\uE70F", T("Manage commands…", "Zarządzaj poleceniami…"), () => Launch(Module("Shell"), "--commands")));
        Add(commands);
        var terminalItem = Item("\uE756", T("Open in Terminal", "Otwórz w terminalu"), () =>
        {
            string terminal = Path.Combine(Local, "Microsoft", "WindowsApps", "wt.exe");
            Process.Start(File.Exists(terminal) ? new ProcessStartInfo(terminal) { ArgumentList = { "-d", Folders[0] } } :
                new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { WorkingDirectory = Folders[0] });
        });
        Add(terminalItem);
        async void LoadApps()
        {
            var apps = new System.Collections.Generic.List<(string Key, string Title, ImageSource? Icon)>();
            var reader = await ShellReader.Value;
            await reader.InvokeAsync(() => FileActions.NativeMenu(null, ["shell:Desktop"], true, list: (key, title, bitmap) =>
            {
                if (key is "Display" or "Personalize" or "properties" or "{9F156763-7844-4DC4-B2B1-901F640F5155}") return;
                bitmap?.Freeze();
                apps.Add((key, title, bitmap));
            }), System.Windows.Threading.DispatcherPriority.Background);
            if (!root.IsLoaded) return;
            // Never resize the active Glass surface or move commands under the pointer.
            if (menu.IsOpen) menu.Closed += Insert;
            else Insert();
            void Insert(object? sender = null, RoutedEventArgs? e = null)
            {
                menu.Closed -= Insert;
                int at = menu.Items.IndexOf(terminalItem) + 1;
                foreach (var (key, title, bitmap) in apps)
                {
                    UIElement icon = bitmap == null ? Glyph("\uE8A7") : new Image { Source = bitmap, Width = 16, Height = 16 };
                    menu.Items.Insert(at++, FileActions.MenuEntry(title, icon, () =>
                    {
                        if (!FileActions.NativeMenu(Window.GetWindow(root), ["shell:Desktop"], true, key)) More();
                    }));
                }
            }
        }
        if (!demo) LoadApps();
        Add(Group("\uE90F", T("System tools", "Narzędzia systemowe"),
            Item("\uE756", T("Run", "Uruchom"), () => Launch(Module("TaskView"), "--run")),
            Item("\uE9D9", T("Task Manager", "Menedżer zadań"), () => Open("taskmgr.exe")),
            Item("\uE8C6", T("Snipping Tool", "Wycinanie ekranu"), () => Open("ms-screenclip:"))));
        Divide();
        Add(Item("\uE713", T("System settings", "Ustawienia systemu"), () => Open("ms-settings:")));
        Add(Item("\uE7F4", T("Display settings", "Ustawienia ekranu"), () => Open("ms-settings:display")));
        Add(Item("\uE790", T("Personalize", "Personalizuj"), () => Open("ms-settings:personalization")));
        Add(Group("\uE80F", "Smooth Shell",
            Item("\uE713", T("Settings", "Ustawienia"), () => Launch(Module("Shell"))),
            Item("\uE91B", T("Wallpaper on this display…", "Tapeta na tym ekranie…"), () => ChooseWallpaper(display)),
            Item("\uE72C", T("Use Windows wallpaper", "Użyj tapety Windows"), () => { File.Delete(WallpaperFile(display)); refresh = true; }),
            Item("\uE74D", T("Recycle Bin", "Kosz"), FileActions.Bin),
            Item("\uE8B7", T("Open desktop folder", "Otwórz folder pulpitu"), () => Open(Folders[0]))));
        Add(Item("\uE712", T("Show more options", "Pokaż więcej opcji"), More));
        return menu;
    }
}
