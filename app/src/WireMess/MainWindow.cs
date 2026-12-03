using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Path = System.IO.Path;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WireMess.Core;
using WireMess.Ui;
using static WireMess.Ui.Dialogs;

namespace WireMess;

/// <summary>
/// The app window: a top bar (live status, Add a device, Add a peripheral, Undo) over six tabs:
/// Map (inspector + diagram), Checks (warnings), Power (per-hub and per-port load), Cables (what each cable carries),
/// Hardware (profiles) and BIOS (what the firmware setup should enable — read-only).
/// </summary>
public sealed class MainWindow : Window
{
    readonly Model md = new();
    readonly MapView map = new();
    readonly IHardwareSource? source;
    readonly Stack<Layout> history = new();
    readonly List<string> log = [];
    Dictionary<string, Dev>? prevDevs;
    bool autoFit = true;

    readonly TextBlock headline = T("", 28, semi: true), status = T("", 14), zoomLabel = T("100%", 14, Pal.Mute);
    readonly Ellipse statusDot = new() { Width = 10, Height = 10, Fill = Pal.Mute };
    readonly Grid insp = new() { ColumnDefinitions = new("*,1.5*"), MinHeight = 84 };
    readonly StackPanel warns = new() { Margin = new Thickness(0, 12, 0, 0) };
    readonly WrapPanel power = new() { Margin = new Thickness(0, 12, 0, 0) };
    readonly Grid cables = new() { Margin = new Thickness(0, 12, 0, 0) };
    readonly StackPanel toasts = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16), Spacing = 8, MaxWidth = 440 };
    readonly StackPanel hardware = new() { Margin = new Thickness(4, 12, 4, 24) };
    readonly StackPanel bios = new() { Margin = new Thickness(4, 12, 4, 24) };
    bool buildingHardware;
    readonly Button undo = new() { Content = "Undo", IsEnabled = false }, addPeripheral = new() { Content = "Add a peripheral" }, addDevice = new() { Content = "Add a device" };
    readonly Button updateBtn = new() { Content = "Update", IsVisible = false };
    Updater.Info? updateInfo;
    readonly ToggleButton fit = new() { Content = "Fit", IsChecked = true };
    readonly ScrollViewer mapScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Pal.Panel };
    readonly TabControl tabs = new() { Margin = new Thickness(12, 4, 12, 0) };
    readonly TabItem checksTab = new() { Header = "Checks" };

    public MainWindow()
    {
        Title = "Wire Mess";
        Width = 1560; Height = 1040; MinWidth = 760; MinHeight = 560;
        if (Program.ShotSize is (double w, double h)) { Width = w; Height = h; }
        Background = Pal.Bg;
        FontFamily = Pal.Font;
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Wire Mess/Assets/wire-mess.ico"))); } catch { }

        md.Lay = Program.GenericDemo ? Desk.DefaultLayout() : LayoutStore.Load();
        if (Program.GenericDemo) Title = "Wire Mess (generic demo: nothing is saved)";
        Content = BuildUi();
        map.Md = md;
        map.SelectionChanged += _ => Inspect();
        map.Propose += async p => await Propose(p);
        map.ConfirmGuess += async (l, e) => await ConfirmGuess(l, e);
        map.ToggleHidden += ToggleHidden;
        map.ZoomWheel += d => SetZoom(map.Zoom * (d > 0 ? 1.1 : 1 / 1.1));
        undo.Click += (_, _) => Undo();
        addPeripheral.Click += async (_, _) => await AddPeripheral();
        addDevice.Click += async (_, _) => await AddDevice();
        updateBtn.Click += async (_, _) => { if (updateInfo is { } i) await ShowUpdateDialog(i); };

        if (OperatingSystem.IsWindows())
        {
            source = new Platform.Windows.WindowsHardwareSource();
            source.Updated += s => Dispatcher.UIThread.Post(() =>
            {
                md.Data = s; md.DataTime = DateTime.Now; md.Live = true;
                if (!md.Lay.seeded)
                {
                    // first run: guess which GPU output feeds each monitor Windows sees, once
                    md.Rebuild();
                    md.Lay.cables.AddRange(Desk.GuessVideoCables(s));
                    md.Lay.seeded = true;
                    Save();
                }
                Refresh();
                if (Program.ShotPath != null)
                {
                    if (Program.ShotLocate && Checks.Warnings(md, md.W).FirstOrDefault(w => w.Focus != null && w.Lvl is Level.Warn or Level.Bad) is { } lw) Locate(lw);
                    DispatcherTimer.RunOnce(SaveShot, TimeSpan.FromSeconds(1.5));
                }
            });
            source.Start();
        }
        Refresh();
        if (Updater.CanAuto() && Updater.DueForAuto(TimeSpan.FromHours(12))) _ = CheckUpdates(auto: true);
    }

    protected override void OnClosed(EventArgs e) { source?.Dispose(); base.OnClosed(e); }

    /// <summary>--shot: renders the window (on the tab given by --shot's third argument) to a PNG and exits.</summary>
    void SaveShot()
    {
        var path = Program.ShotPath;
        if (path == null) return;
        Program.ShotPath = null;
        var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
        using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(size);
        bmp.Render(this);
        using var fs = File.Create(path);
#pragma warning disable CS0618 // PNG with default options is all --shot needs
        bmp.Save(fs);
#pragma warning restore CS0618
        Close();
    }

    // ---------------- window layout ----------------

    Control BuildUi()
    {
        // top bar
        var pill = new Border
        {
            BorderBrush = Pal.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(99), Padding = new Thickness(12, 7), VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { statusDot, status } },
        };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { updateBtn, addDevice, addPeripheral, undo },
        };
        var bar = new DockPanel { Margin = new Thickness(16, 10) };
        DockPanel.SetDock(pill, Dock.Left); DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(pill); bar.Children.Add(right);

        // Map tab
        var zoomOut = new Button { Content = "−", Width = 36 }; zoomOut.Click += (_, _) => SetZoom(map.Zoom - .1);
        var zoomIn = new Button { Content = "+", Width = 36 }; zoomIn.Click += (_, _) => SetZoom(map.Zoom + .1);
        var reset = new Button { Content = "100%" }; reset.Click += (_, _) => SetZoom(1);
        fit.IsCheckedChanged += (_, _) => { autoFit = fit.IsChecked == true; if (autoFit) FitMap(); };
        var zoomBar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 6),
            Children = { T("Zoom", 14, Pal.Mute), zoomOut, zoomLabel, zoomIn, reset, fit, T("Ctrl + mouse wheel zooms; scroll to pan.", 13, Pal.Mute) },
        };
        foreach (var c in zoomBar.Children) c.VerticalAlignment = VerticalAlignment.Center;
        map.HorizontalAlignment = HorizontalAlignment.Center;
        mapScroll.Content = map;
        mapScroll.SizeChanged += (_, _) => { if (autoFit) FitMap(); };
        var mapFrame = new Border { BorderBrush = Pal.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = mapScroll };

        // first row: what the colours and marks on the map are; second row: which way things flow
        var legendCables = Legend(("USB 3", Pal.Usb3), ("USB 2", Pal.Usb2), ("DisplayPort / HDMI", Pal.Video), ("USB-C video + USB + power", Pal.UsbC), ("3.5 mm audio", Pal.Audio), ("Bluetooth", Pal.Bt));
        legendCables.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 18, 4),
            Children =
            {
                new Ellipse { Width = 14, Height = 14, Stroke = Pal.Guess, StrokeThickness = 1.6, StrokeDashArray = [2, 2], VerticalAlignment = VerticalAlignment.Center },
                T("Guessed socket: click to confirm", 13, Pal.Mute),
            },
        });
        var legendFlow = new WrapPanel { Margin = new Thickness(4, 2, 4, 0) };
        legendFlow.Children.Add(Pad(T("▲ computer = upstream port (cable goes to a computer)", 13, Pal.Up), 0, 0, 18, 4));
        legendFlow.Children.Add(Pad(T("▼ devices = downstream port (plug devices in)", 13, Pal.Down), 0, 0, 18, 4));
        legendFlow.Children.Add(T("Arrows point from the computer toward the device", 13, Pal.Mute));
        var legend1 = new StackPanel { Children = { legendCables, legendFlow } };

        var mapTab = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), Margin = new Thickness(0, 8, 0, 8) };
        var inspBox = new Border { BorderBrush = Pal.Usb3, BorderThickness = new Thickness(4, 1, 1, 1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 10), Child = insp };
        Grid.SetRow(zoomBar, 1); Grid.SetRow(mapFrame, 2); Grid.SetRow(legend1, 3);
        mapTab.Children.Add(inspBox); mapTab.Children.Add(zoomBar); mapTab.Children.Add(mapFrame); mapTab.Children.Add(legend1);

        // Checks tab
        var checks = new StackPanel { Margin = new Thickness(4, 12, 4, 24) };
        checks.Children.Add(headline);
        checks.Children.Add(Pad(T("The same rules run before any change you make on the map.", 14, Pal.Mute), 0, 4, 0, 0));
        checks.Children.Add(warns);
        var notes = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        checks.Children.Add(new Expander { Background = Pal.Panel, BorderBrush = Pal.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Header = "What the map can't see", Content = notes, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch });
        foreach (var s in new[]
        {
            "Windows reports every USB device, which hub port it's on, its speed and declared power; which monitors are attached and over what; paired Bluetooth devices; and network links.",
            "It can't report which physical socket a hub port is. You teach that once by dragging a device to its real socket, and the map remembers it for anything plugged in there later.",
            "Nothing plugged into another computer (a laptop, a Raspberry Pi) is visible, and neither are cables to nothing (unused monitor inputs, audio jacks). Those are drawn as you set them.",
            "KVM: a monitor with a USB hub gives it to the computer whose input it's showing. When it switches to another computer, its devices leave this PC and are logged as unplugged.",
            "Your layout is saved in " + LayoutStore.File_ + ".",
        }) notes.Children.Add(Pad(T("•  " + s, 14, Pal.Mute), 0, 0, 0, 6));
        checksTab.Content = new ScrollViewer { Content = checks };

        // Power tab
        var powerPage = new StackPanel { Margin = new Thickness(4, 12, 4, 24) };
        powerPage.Children.Add(T("USB power", 24, semi: true));
        powerPage.Children.Add(Pad(T("Draw is what each device declares (its USB bMaxPower): a ceiling, so real draw is usually lower. Limits are the USB spec for each port type. A self-powered hub feeds its ports from its own supply, not the computer's.", 15, Pal.Mute), 0, 6, 0, 0));
        powerPage.Children.Add(power);

        // Cables tab
        var cablePage = new StackPanel { Margin = new Thickness(4, 12, 4, 24) };
        cablePage.Children.Add(T("Cables and what they carry", 24, semi: true));
        cablePage.Children.Add(Pad(T("Each cable's limit is set by the weaker of its two ends. Hover a value for the reason. Video rates are what the picture can actually use after line coding.", 15, Pal.Mute), 0, 6, 0, 0));
        cablePage.Children.Add(cables);

        tabs.ItemsSource = new[]
        {
            new TabItem { Header = "Map", Content = mapTab }, checksTab,
            new TabItem { Header = "Power", Content = new ScrollViewer { Content = powerPage } },
            new TabItem { Header = "Cables", Content = new ScrollViewer { Content = cablePage } },
            new TabItem { Header = "Hardware", Content = new ScrollViewer { Content = hardware } },
            new TabItem { Header = "BIOS", Content = new ScrollViewer { Content = bios } },
        };
        if (Program.ShotTab is int ti) tabs.SelectedIndex = ti;

        var root = new Grid { RowDefinitions = new("Auto,*,Auto") };
        var top = new Border { BorderBrush = Pal.Rule, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
        Grid.SetRow(tabs, 1);
        Grid.SetRowSpan(toasts, 2);
        // support link, bottom right
        var support = new TextBlock
        {
            Text = "Support Wire Mess · yakcave.io", FontSize = 12, Foreground = Pal.Mute, Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 2, 18, 6),
        };
        ToolTip.SetTip(support, "https://yakcave.io");
        support.PointerEntered += (_, _) => { support.Foreground = Pal.Ink; support.TextDecorations = TextDecorations.Underline; };
        support.PointerExited += (_, _) => { support.Foreground = Pal.Mute; support.TextDecorations = null; };
        support.PointerPressed += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = "https://yakcave.io", UseShellExecute = true }); }
            catch (Exception ex) { Toast("Couldn't open the browser: " + ex.Message); }
        };
        Grid.SetRow(support, 2);
        root.Children.Add(top); root.Children.Add(tabs); root.Children.Add(support); root.Children.Add(toasts);
        return root;
    }

    void FitMap()
    {
        // fit the whole map, but never below 85% (text stays legible) or above 135%
        double w = mapScroll.Bounds.Width - 4, h = mapScroll.Bounds.Height - 4;
        if (w > 0 && h > 0) ApplyZoom(Math.Clamp(Math.Min(w / Desk.Width, h / Desk.Height), .85, 1.35));
    }

    /// <summary>A tab title with a small count badge, or just the title when the count is 0.</summary>
    static Control TabHeader(string title, int count, IBrush colour)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        sp.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
        if (count > 0)
            sp.Children.Add(new Border
            {
                Background = colour, CornerRadius = new CornerRadius(99), MinWidth = 22, Padding = new Thickness(7, 1), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0),
                Child = new TextBlock { Text = count.ToString(), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Pal.Bg, HorizontalAlignment = HorizontalAlignment.Center },
            });
        return sp;
    }

    /// <summary>From a check: go to the map, select what it's about, scroll it into view and outline it.</summary>
    void Locate(Warning w)
    {
        if (w.Focus is not { Length: > 0 } focus) return;
        tabs.SelectedIndex = 0;
        var first = focus[0];
        map.Sel = first.StartsWith("n:") ? new Selection("n", first[2..]) : new Selection("p", first);
        map.Highlight = focus;
        Inspect();
        map.InvalidateVisual();
        // after the Map tab has laid out, centre the area on screen
        Dispatcher.UIThread.Post(() =>
        {
            if (map.FocusBounds(focus) is not { } r) return;
            double z = map.Zoom, vw = mapScroll.Viewport.Width, vh = mapScroll.Viewport.Height;
            double ox = Math.Max(0, (map.Bounds.Width - Desk.Width * z) / 2);
            var cx = r.Center.X * z + ox - vw / 2; var cy = r.Center.Y * z - vh / 2;
            mapScroll.Offset = new Vector(Math.Clamp(cx, 0, Math.Max(0, mapScroll.Extent.Width - vw)), Math.Clamp(cy, 0, Math.Max(0, mapScroll.Extent.Height - vh)));
        }, DispatcherPriority.Background);
    }

    void SetZoom(double z)
    {
        autoFit = false;
        fit.IsChecked = false;
        ApplyZoom(z);
    }

    void ApplyZoom(double z)
    {
        map.Zoom = z;
        zoomLabel.Text = $"{Math.Round(map.Zoom * 100)}%";
    }

    static Control Pad(Control c, double l, double t, double r, double b) { c.Margin = new Thickness(l, t, r, b); return c; }
    static Control Section(string s) => Pad(T(s, 22, semi: true), 0, 30, 0, 6);

    static WrapPanel Legend(params (string text, IBrush brush)[] items)
    {
        var w = new WrapPanel { Margin = new Thickness(4, 8, 4, 0) };
        foreach (var (text, brush) in items)
            w.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 18, 4),
                Children = { new Border { Width = 22, Height = 4, Background = brush, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center }, T(text, 13, Pal.Mute) },
            });
        return w;
    }

    // ---------------- refresh ----------------

    void Refresh()
    {
        md.Rebuild();
        DiffLog();
        map.InvalidateMeasure();
        map.InvalidateVisual();
        Panels();
        Inspect();
        undo.IsEnabled = history.Count > 0;
        HardwarePage();
        BiosPage();
        statusDot.Fill = md.Live ? Pal.Ok : Pal.Mute;
        status.Text = md.Live ? $"Live · last change {md.DataTime:HH:mm:ss}" : OperatingSystem.IsWindows() ? "Reading this PC…" : "No hardware reader for this OS yet";
    }

    void DiffLog()
    {
        var now = md.W.Devs.Concat(md.W.Tray).Where(x => x.Live && x.HubFor == null).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First());
        if (prevDevs != null && md.Live)
        {
            foreach (var (id, x) in now.Where(k => !prevDevs.ContainsKey(k.Key)))
            {
                map.NewIds.Add(id);
                DispatcherTimer.RunOnce(() => { map.NewIds.Remove(id); map.InvalidateVisual(); }, TimeSpan.FromSeconds(20));
                Note($"{DateTime.Now:HH:mm:ss} Plugged in: {x.Name}{(x.Sock != null ? " → " + md.Pn(x.Sock) : " (not placed yet)")}");
            }
            foreach (var (_, x) in prevDevs.Where(k => !now.ContainsKey(k.Key)))
                Note($"{DateTime.Now:HH:mm:ss} Unplugged: {x.Name}{(x.Sock != null ? " from " + md.Pn(x.Sock) : "")}");
        }
        if (md.Live) prevDevs = now;
        void Note(string m) { log.Insert(0, m); if (log.Count > 30) log.RemoveAt(30); Toast(m); }
    }

    // ---------------- delete ----------------

    /// <summary>
    /// What deleting the current map selection would do: the layout change and a label, or null and the reason it can't be
    /// deleted (Windows sees it, or it is part of this PC). Used by the Delete key and the inspector's Delete buttons.
    /// </summary>
    (Action<Layout>? Change, string Label, string? Why) Deleter(Selection? sel)
    {
        var W = md.W;
        if (sel == null) return (null, "", null);
        if (sel.T == "c" && int.TryParse(sel.Id, out var ci) && ci < W.Links.Count)
        {
            var l = W.Links[ci];
            return l.T switch
            {
                "man" => (ly => ly.cables.RemoveAt(l.I), "Delete cable", null),
                "mdev" => (ly => ly.devs.RemoveAt(l.Dev!.Idx), "Delete cable and device", null),
                "dev" => (null, "", "Windows sees this device, so it's really plugged in there. Unplug it, or drag it to the socket it's really in."),
                "hubup" => (null, "", "Windows sees this hub cable. Unplug it, or drag its end to the socket it's really in."),
                "bt" => (null, "", "Unpair it in Windows' Bluetooth settings to remove it."),
                _ => (null, "", null),
            };
        }
        if (sel.T == "b") return (null, "", "Unpair it in Windows' Bluetooth settings to remove it.");
        if (sel.T is "d" && md.S.Dyn.TryGetValue(sel.Id, out var q))
        {
            var o = q.Dev ?? q.Tray;
            if (o == null) return (null, "", null);
            if (o.Manual) return (ly => ly.devs.RemoveAt(o.Idx), "Delete device", null);
            return (null, "", o.HubFor != null ? "Windows sees this hub. Drag it onto the socket it's in instead." : "Windows sees this device. Unplug it to remove it.");
        }
        if (sel.T == "n" && Desk.Nodes.TryGetValue(sel.Id, out var n))
        {
            var node = sel.Id;
            var kind = Desk.KindOf(node);
            if (n.GroupIndex > 0)
            {
                int i = n.GroupIndex - 1;
                return (ly => { if (ly.hw?.pcs != null && i < ly.hw.pcs.Count) ly.hw.pcs.RemoveAt(i); }, $"Delete {n.Group}", null);
            }
            if (Desk.Devices.FirstOrDefault(d => d.Node == node) is { P: not null } dev)
            {
                var entry = (md.Lay.hw?.devices ?? []).FirstOrDefault(e => { var ps = e.Split('#'); return ps[0] == dev.P.Id && (ps.Length > 1 ? "-" + ps[1] : "") == node[dev.P.NodeId.Length..]; }) ?? dev.P.Id;
                return (ly => ly.hw?.devices?.Remove(entry), "Delete device", null);
            }
            if (Desk.Computer?.NodeId == node) return (ly => { ly.hw!.computer = null; ly.hw!.laptop = null; }, "Delete computer", null);
            if (Desk.Monitors.FirstOrDefault(m => m.NodeId == node) is { } mon)
                return (ly => ly.hw!.monitors = Desk.Monitors.Where(m => m != mon && !Generic.Is(m)).Select(m => m.Id).ToList(), "Delete monitor", null);
            if (kind == "case") return (ly => ly.hw!.@case = null, "Delete case front", null);
            if (kind is "board" or "gpu") return (null, "", "This PC's own board and graphics card stay. Change them on the Hardware tab.");
        }
        return (null, "", null);
    }

    /// <summary>Minimises or restores a panel. A view setting: saved with the layout, but not an undoable change.</summary>
    void ToggleHidden(string node)
    {
        if (!md.Lay.hidden.Remove(node)) md.Lay.hidden.Add(node);
        Save();
        map.Sel = null;
        Refresh();
    }

    void DeleteSelected()
    {
        var sel = map.Sel;
        var (change, label, why) = Deleter(sel);
        if (change == null) { if (why != null) Toast(why); return; }
        map.Sel = null;
        Commit(change, label.Replace("Delete", "Deleted"));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key is not (Key.Delete or Key.Back) || tabs.SelectedIndex != 0) return;
        if (FocusManager?.GetFocusedElement() is TextBox) return;
        DeleteSelected();
        e.Handled = true;
    }

    /// <summary>The inspector's Delete button for the selection, or a short note on why it can't be deleted.</summary>
    Control? DeleteButton()
    {
        var (change, label, why) = Deleter(map.Sel);
        if (change == null) return why == null ? null : Pad(T(why, 13, Pal.Mute), 0, 6, 0, 0);
        var b = new Button { Content = label + "  (Del)", Margin = new Thickness(0, 6, 0, 0), Foreground = Pal.Bad };
        b.Click += (_, _) => DeleteSelected();
        return b;
    }

    // ---------------- inspector ----------------

    void Inspect()
    {
        insp.Children.Clear();
        var left = new StackPanel { Spacing = 4 };
        var right = new StackPanel { Spacing = 4, Margin = new Thickness(28, 0, 0, 0) };
        Grid.SetColumn(right, 1);
        insp.Children.Add(left);
        insp.Children.Add(right);
        var sel = map.Sel;
        var W = md.W;
        void Dl(params (string k, string? v)[] rows) => right.Children.Add(Rows(rows.Where(x => !string.IsNullOrEmpty(x.v)).Select(x => (x.k, x.v!, Pal.Ink)).ToArray()));

        if (sel == null)
        {
            left.Children.Add(T("Click anything in the diagram", 17, semi: true));
            left.Children.Add(T("Drag a cable end to move it, drag from an empty socket to start a new cable, or drag a device onto the socket it's really in. Click a gold ring to confirm a guess. Each change shows its warnings before it's saved.", 14, Pal.Mute));
            right.Children.Add(T("Recent changes", 14, Pal.Mute, true));
            if (log.Count == 0) right.Children.Add(T(md.Live ? "Nothing plugged or unplugged since the app opened." : "Waiting for the first reading.", 14, Pal.Mute));
            foreach (var m in log.Take(4)) right.Children.Add(T("•  " + m, 14, Pal.Mute));
            return;
        }
        if (sel.T == "c" && int.TryParse(sel.Id, out var ci) && ci < W.Links.Count)
        {
            var l = W.Links[ci];
            var src = l.T switch
            {
                "hubup" => $"Windows sees the {Desk.Hubs[l.Mon!].Name}'s hub on this PC", "dev" => "Windows sees this device", "mdev" => "Added by you",
                "bt" => "Paired in Windows", _ => l.Src ?? "Added by you",
            };
            left.Children.Add(T(Routing.Printed(md, l), 17, semi: true));
            left.Children.Add(T($"{md.Pn(l.A)}  →  {md.Pn(l.B)}", 14));
            left.Children.Add(T(src, 13, Pal.Mute));
            foreach (var (end, ok) in new[] { (l.A, l.OkA), (l.B, l.OkB) })
                if (!ok && Desk.Ports.ContainsKey(end)) left.Children.Add(T("guessed: " + md.Pn(end), 13, Pal.Guess));
            if (DeleteButton() is { } delC) left.Children.Add(delC);
            right.Children.Add(T("Carries", 14, Pal.Mute, true));
            right.Children.Add(Rows(Capabilities.Of(md, l).Caps.Select(c => (c.What, (c.Yes ? "✓  " : "✗  ") + c.Detail, c.Yes ? Pal.Ink : Pal.Mute)).ToArray()));
            return;
        }
        if ((sel.T is "d" or "b") && md.S.Dyn.TryGetValue(sel.Id, out var q))
        {
            if (q.Bt != null)
            {
                left.Children.Add(T(q.Bt.Name, 17, semi: true));
                left.Children.Add(T("Bluetooth, through " + (Desk.BluetoothPort is string bp && Desk.Ports.TryGetValue(bp, out var bpp) ? bpp.Label : "the PC"), 14, Pal.Mute));
                right.Children.Add(T(q.Bt.Connected == false ? "Paired but not connected right now." : q.Bt.Connected == true ? "Connected." : "Paired.", 14, Pal.Mute));
                if (DeleteButton() is { } delB) left.Children.Add(delB);
                return;
            }
            var o = q.Dev ?? q.Tray!;
            left.Children.Add(T(o.Name, 17, semi: true));
            left.Children.Add(T((o.HubFor != null ? "Monitor USB hub" : o.Manual ? "Added by you" : "USB " + o.Vp) + (o.Sock != null ? " · in " + md.Pn(o.Sock) : " · not placed yet"), 14, Pal.Mute));
            if (o.Sock != null && !o.Ok) left.Children.Add(T("socket guessed", 13, Pal.Guess));
            string? where = o.Key == null ? null : o.Key.StartsWith("R|") ? "PC USB controller port " + o.Key.Split('|')[2] : $"{Desk.Hubs[o.Key.Split(':')[0]].Name} hub port {o.Key.Split(':')[1]}";
            Dl(("Speed", o.Speed), ("Declares", o.HubFor == null ? $"{o.Draw} mA{(o.Self ? " (self-powered)" : "")}" : null),
                ("USB 2 load", o.Bw > 0 ? $"~{(o.Bw < 1 ? "<1" : Math.Round(o.Bw).ToString())} Mbps (estimate)" : null), ("Windows", where),
                ("Behind it", o.Kids.Count > 0 ? string.Join("\n", o.Kids.Select(k => k.Name)) : null));
            if (o.HubFor == null || o.Vps.Count > 0 || o.Manual) { left.Children.Add(T("Pill icon", 14, Pal.Mute)); left.Children.Add(IconPicker(o)); }
            if (DeleteButton() is { } delD) left.Children.Add(delD);
            return;
        }
        if (sel.T == "n" && Desk.Nodes.TryGetValue(sel.Id, out var n))
        {
            var ls = W.Links.Where(l => new[] { l.A, l.B }.Any(x => Desk.Ports.TryGetValue(x, out var p) && p.Node == sel.Id)).ToList();
            left.Children.Add(T((n.Group != null ? n.Group + " · " : "") + n.Name, 17, semi: true));
            left.Children.Add(T(n.Sub, 14, Pal.Mute));
            var minBtn = new Button { Content = "Minimise", Margin = new Thickness(0, 6, 0, 0) };
            var minNode = sel.Id;
            minBtn.Click += (_, _) => ToggleHidden(minNode);
            var nodeBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { minBtn } };
            if (DeleteButton() is { } delN) nodeBtns.Children.Add(delN);
            left.Children.Add(nodeBtns);
            right.Children.Add(T($"{ls.Count} cable{(ls.Count == 1 ? "" : "s")}", 15));
            foreach (var l in ls)
            {
                var mine = Desk.Ports.TryGetValue(l.A, out var pa) && pa.Node == sel.Id ? l.A : l.B;
                right.Children.Add(T($"{Desk.Ports[mine].DisplayLabel} → {md.Pn(World.OtherEnd(l, mine))}", 14, Pal.Mute));
            }
            return;
        }
        if (sel.T == "p" && Desk.Ports.TryGetValue(sel.Id, out var port))
        {
            var ls = W.Occ.GetValueOrDefault(port.Id, []);
            var load = W.Devs.Where(x => x.Sock == port.Id).Sum(x => x.Draw);
            var spec = Capabilities.SpecOf(port);
            left.Children.Add(T(port.DisplayLabel, 17, semi: true));
            left.Children.Add(T(Desk.Nodes[port.Node!].Name, 14, Pal.Mute));
            var (dir, brush) = Direction(port);
            if (dir != null) left.Children.Add(new Border { BorderBrush = brush, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 2, 0, 2), Child = T(dir, 14, Pal.Mute) });
            if (port.Info != null) left.Children.Add(T(port.Info, 14, Pal.Mute));
            Dl(("Type", port.Sp), ("Controller", port.Bus), ("Data", spec.DataGbps > 0 ? "up to " + CableCaps.Rate(spec.DataGbps) : null),
                ("Video", spec.Video != null ? $"{spec.Video}, {spec.VideoGbps:0.#} Gbps usable{(spec.Dsc ? ", DSC" : "")}" : null),
                ("Power out", spec.PowerOutW > 0 ? $"{spec.PowerOutW:0.#} W" : null), ("Load", port.Limit > 0 ? $"{load} of {port.Limit} mA declared" : null),
                ("Goes to", ls.Count > 0 ? string.Join("\n", ls.Select(l => md.Pn(World.OtherEnd(l, port.Id)))) : "nothing"));
            if (!port.Nc && port.Kind != "chip") right.Children.Add(T(ls.Count > 0 ? "Drag from here to move this cable." : "Drag from here to add a cable.", 13, Pal.Mute));
            return;
        }
        map.Sel = null;
        Inspect();
    }

    /// <summary>The inspector's pill-icon chooser: "automatic" follows the name, anything else is stored per device.</summary>
    Control IconPicker(Dev o)
    {
        var items = new List<string> { "Automatic (from the name)" };
        items.AddRange(Icons.Known.Select(k => k.Label));
        var combo = new ComboBox { ItemsSource = items, MinWidth = 240, Margin = new Thickness(0, 2, 0, 4) };
        int want = o.Icon == null ? 0 : Array.FindIndex(Icons.Known, k => k.Id == o.Icon) + 1;
        combo.SelectedIndex = want > 0 ? want : 0;
        string? key = o.HubFor ?? o.Vps.FirstOrDefault();
        int was = combo.SelectedIndex;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex == was) return;
            string? id = combo.SelectedIndex <= 0 ? null : Icons.Known[combo.SelectedIndex - 1].Id;
            if (o.Manual) Commit(ly => { var m = ly.devs.FirstOrDefault(x => x.id == o.Id); if (m != null) m.icon = id; }, $"Icon for {o.Name}: {(id == null ? "automatic" + $" ({Icons.Label(o.Type)})" : Icons.Label(id))}");
            else if (key != null) Commit(ly => { if (id == null) ly.icons.Remove(key); else ly.icons[key] = id; }, $"Icon for {o.Name}: {(id == null ? "automatic" + $" ({Icons.Label(o.Type)})" : Icons.Label(id))}");
        };
        return combo;
    }

    static Grid Rows((string k, string v, IBrush fg)[] rows)
    {
        var g = new Grid { ColumnDefinitions = new("Auto,*") };
        for (int r = 0; r < rows.Length; r++)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var a = T(rows[r].k, 14, Pal.Mute); Grid.SetRow(a, r); a.Margin = new Thickness(0, 0, 14, 3);
            var b = T(rows[r].v, 14, rows[r].fg); Grid.SetRow(b, r); Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
        }
        return g;
    }

    (string?, IBrush) Direction(Port p)
    {
        var m = Desk.MonitorOf(p.Id);
        var hub = m != null && Desk.Hubs.TryGetValue(m, out var hd) ? hd : null;
        if (p.Has("up") && hub != null)
            return ($"▲ Upstream (toward a computer). This is where the {hub.Name} connects to a PC or MacBook. Data and power flow from the computer into the monitor here, so a device plugged into this port gets nothing. Plug devices into the ▼ ports ({string.Join(", ", hub.Downs.Select(s => Desk.Ports[s].DisplayLabel))}).", Pal.Up);
        if (p.Hub != null && hub != null)
        {
            var ups = Checks.UpLinks(md, md.W, m!).Select(l => md.Pn(hub.Ups.Contains(l.A) ? l.B : l.A)).ToList();
            return ($"▼ Downstream (toward devices). Plug devices in here. They reach the computer that a ▲ port of the {hub.Name} is cabled to{(ups.Count > 0 ? $" (now: {string.Join(", ", ups)})" : ", and right now none is, so they won't work")}.", Pal.Down);
        }
        if (p.Has("host")) return ("▼ Computer port. Devices plug in here, and so does a monitor's ▲ upstream cable, to turn on that monitor's USB ports.", Pal.Down);
        if (p.Has("vout")) return ("Video out: the picture leaves here toward a monitor.", Pal.Rule);
        if (p.Has("vin")) return ("Video in: the picture arrives here from a computer.", Pal.Rule);
        return (null, Pal.Rule);
    }

    // ---------------- hardware profiles ----------------

    /// <summary>The Hardware tab: what Windows reports, which profile fills each slot, and profile load errors.</summary>
    void HardwarePage()
    {
        buildingHardware = true;
        hardware.Children.Clear();
        var sel = md.Lay.hw ??= new HwSelection();
        var data = md.Data;
        hardware.Children.Add(T("Hardware profiles", 24, semi: true));
        hardware.Children.Add(Pad(T("The map is drawn from profiles: one data file per motherboard, graphics card, case, monitor and computer, describing its ports and how Windows' USB controllers lead to them. Auto picks the profile that matches what Windows reports. Windows can't identify a case or a computer, so choose those yourself.", 15, Pal.Mute), 0, 6, 0, 12));

        var grid = new Grid { ColumnDefinitions = new("170,320,*") };
        int row = 0;
        void Slot(string label, string kind, string? current, bool auto, string status, Action<string?> set)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var items = new List<(string text, string? id)>();
            if (auto) items.Add(("Auto", null));
            if (auto && kind is "board" or "gpu") items.Add(("Generic (from what Windows reports)", Generic.Id));
            items.Add(("None", "none"));
            items.AddRange(Desk.Catalog.OfKind(kind).Select(p => (Desk.StripPc(p.Name), (string?)p.Id)));
            var box = new ComboBox { ItemsSource = items.Select(i => i.text).ToList(), MinWidth = 300, Margin = new Thickness(0, 4, 12, 4) };
            var cur = current ?? (auto ? null : "none");
            box.SelectedIndex = Math.Max(0, items.FindIndex(i => i.id == cur));
            box.SelectionChanged += (_, _) =>
            {
                if (buildingHardware || box.SelectedIndex < 0) return;
                var id = items[box.SelectedIndex].id;
                set(id);
            };
            var l = T(label, 15); l.VerticalAlignment = VerticalAlignment.Center;
            var s = T(status, 14, Pal.Mute); s.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(l, row); Grid.SetRow(box, row); Grid.SetColumn(box, 1); Grid.SetRow(s, row); Grid.SetColumn(s, 2);
            grid.Children.Add(l); grid.Children.Add(box); grid.Children.Add(s);
            row++;
        }
        string AutoStatus(Profile? used, string? choice, string what) =>
            choice == Generic.Id ? "generic view, built from what Windows reports"
            : choice != null ? (used != null ? "chosen by you" : "")
            : Generic.Is(used) ? $"no profile matches {what}: showing a generic view"
            : used != null ? $"matched {what}" + (used.Unverified ? " (layout not verified)" : "") : data == null ? "waiting for the first reading" : $"no profile matches {what}";

        // the PC this app runs on; its name labels its panels and checks
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var nl = T("This PC's name", 15); nl.VerticalAlignment = VerticalAlignment.Center;
            var nameBox = new TextBox { Text = Desk.MainPcName, MinWidth = 300, Margin = new Thickness(0, 4, 12, 4) };
            void SaveName()
            {
                var v = nameBox.Text?.Trim();
                if (string.IsNullOrEmpty(v) || v == Desk.MainPcName) return;
                Commit(l => l.hw!.name = v, $"Renamed this PC to {v}");
            }
            nameBox.LostFocus += (_, _) => SaveName();
            nameBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) SaveName(); };
            var ns = T("the computer running Wire Mess, the one Windows readings come from", 14, Pal.Mute); ns.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(nl, row); Grid.SetRow(nameBox, row); Grid.SetColumn(nameBox, 1); Grid.SetRow(ns, row); Grid.SetColumn(ns, 2);
            grid.Children.Add(nl); grid.Children.Add(nameBox); grid.Children.Add(ns);
            row++;
        }
        var boardWhat = data?.Board is { } b ? $"{b.Manufacturer} {b.Product}" : "the motherboard";
        Slot("Motherboard", "board", sel.board, true, AutoStatus(Desk.Board, sel.board, boardWhat), v => Commit(l => l.hw!.board = v, "Motherboard profile changed"));
        var gpuWhat = data != null && data.Gpus.Count > 0 ? string.Join(", ", data.Gpus) : "the graphics card";
        Slot("Graphics card", "gpu", sel.gpu, true, AutoStatus(Desk.Gpu, sel.gpu, gpuWhat), v => Commit(l => l.hw!.gpu = v, "Graphics card profile changed"));
        Slot("Case", "case", sel.@case, false, "", v => Commit(l => l.hw!.@case = v == "none" ? null : v, "Case changed"));
        Slot("Computer", "computer", sel.computer ?? sel.laptop, false, "", v => Commit(l => { l.hw!.computer = v == "none" ? null : v; l.hw!.laptop = null; }, "Computer changed"));

        var autoMon = new CheckBox { Content = "Pick monitors automatically (the ones Windows sees)", IsChecked = sel.monitors == null, Margin = new Thickness(0, 10, 0, 4) };
        autoMon.IsCheckedChanged += (_, _) =>
        {
            if (buildingHardware) return;
            if (autoMon.IsChecked == true) Commit(l => l.hw!.monitors = null, "Monitors picked automatically");
            else Commit(l => l.hw!.monitors = Desk.Monitors.Select(m => m.Id).ToList(), "Monitors set by you");
        };
        Grid.SetRow(autoMon, row); Grid.SetColumnSpan(autoMon, 3);
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); grid.Children.Add(autoMon); row++;
        if (sel.monitors != null)
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var cur = k < sel.monitors.Count ? sel.monitors[k] : "none";
                Slot(k == 0 ? "Monitor (left)" : k == 1 ? "Monitor 2" : "Monitor 3", "monitor", cur, false, "", v => Commit(l =>
                {
                    var list = l.hw!.monitors ?? [];
                    while (list.Count <= k) list.Add("none");
                    list[k] = v ?? "none";
                    l.hw.monitors = list.Where(x => x != "none").ToList();
                }, "Monitors changed"));
            }
        else
            foreach (var m in Desk.Monitors)
            {
                var seen = data?.Mon.FirstOrDefault(x => Desk.MonitorMatches(m, x));
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var a = T("Monitor", 15); var c = T(m.Name, 15); var s = T(seen == null ? "" : Generic.Is(m) ? $"no profile matches {seen.Name} ({seen.Mfg} {seen.Code}): showing a generic view" : $"matched {seen.Name} ({seen.Mfg} {seen.Code}) on {seen.Conn}", 14, Pal.Mute);
                foreach (var (ctl, col) in new[] { (a, 0), (c, 1), (s, 2) }) { ctl.Margin = new Thickness(0, 6); Grid.SetRow(ctl, row); Grid.SetColumn(ctl, col); grid.Children.Add(ctl); }
                row++;
            }
        hardware.Children.Add(grid);

        if (Desk.Devices.Count > 0)
        {
            hardware.Children.Add(Pad(T("Devices", 15, semi: true), 0, 12, 0, 4));
            var devs = sel.devices ?? [];
            foreach (var (dp, node) in Desk.Devices)
            {
                var entry = devs.FirstOrDefault(e => { var ps = e.Split('#'); return ps[0] == dp.Id && (ps.Length > 1 ? "-" + ps[1] : "") == node[dp.NodeId.Length..]; }) ?? dp.Id;
                var devRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 2) };
                var rm = new Button { Content = "Remove" };
                rm.Click += (_, _) => Commit(l => l.hw!.devices?.Remove(entry), $"Removed {Desk.Nodes[node].Name}");
                devRow.Children.Add(new TextBlock { Text = Desk.Nodes[node].Name + (dp.Unverified ? "  (layout not verified)" : ""), Width = 470, VerticalAlignment = VerticalAlignment.Center, Foreground = Pal.Ink });
                devRow.Children.Add(rm);
                hardware.Children.Add(devRow);
            }
        }

        if (sel.pcs is { Count: > 0 } pcs)
        {
            hardware.Children.Add(Pad(T("Other PCs", 15, semi: true), 0, 12, 0, 2));
            hardware.Children.Add(Pad(T("Drawn from their profiles. Windows here can't see inside them, so their cables are as you set them.", 14, Pal.Mute), 0, 0, 0, 4));
            foreach (var pc in pcs.ToList())
            {
                var parts = new[] { pc.board, pc.gpu, pc.@case }.Where(x => x != null).Select(x => Desk.Catalog.Get(x!)?.Name.Replace("PC · ", "") ?? x).ToList();
                var pcRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 2) };
                var rm = new Button { Content = "Remove" };
                var idx = pcs.IndexOf(pc);
                rm.Click += (_, _) => Commit(l => { if (l.hw!.pcs != null && idx < l.hw.pcs.Count) l.hw.pcs.RemoveAt(idx); }, $"Removed {pc.name}");
                pcRow.Children.Add(new TextBlock { Text = $"{pc.name}: {string.Join(", ", parts)}", Width = 470, VerticalAlignment = VerticalAlignment.Center, Foreground = Pal.Ink, TextWrapping = TextWrapping.Wrap });
                pcRow.Children.Add(rm);
                hardware.Children.Add(pcRow);
            }
        }

        hardware.Children.Add(Section("Export as profile"));
        hardware.Children.Add(T("Saves a piece of hardware as a profile file, including what you've taught the map: sockets you've confirmed, a monitor hub you've identified, the upstream port you've confirmed. Use it to turn a generic view into a real profile, or to improve an existing one. Edit the file to add positions and labels, then share it by adding it to the repo's profiles folder.", 15, Pal.Mute));
        var exportRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (slot, label) in new[] { ("board", Desk.Board == null ? null : Desk.StripPc(Desk.Board.Name)), ("gpu", Desk.Gpu?.Name) }.Concat(Desk.Monitors.Select(m => (m.NodeId, (string?)m.Name))))
        {
            if (label == null) continue;
            var eb = new Button { Content = label, Margin = new Thickness(0, 0, 10, 8) };
            var s = slot;
            eb.Click += async (_, _) => await ExportProfile(s);
            exportRow.Children.Add(eb);
        }
        hardware.Children.Add(exportRow);

        hardware.Children.Add(Section("Updates"));
        hardware.Children.Add(T("This build is " + Updater.Version + (Updater.Packaged ? "" : " — a dev or demo run, which never updates itself."), 15, Pal.Mute));
        var autoUp = new CheckBox { Content = "Check for a new release when the app starts", IsChecked = !Updater.Load().Disabled, IsEnabled = Updater.Packaged, Margin = new Thickness(0, 8, 0, 0) };
        autoUp.IsCheckedChanged += (_, _) => { if (buildingHardware) return; Updater.SetAuto(autoUp.IsChecked == true); };
        var checkBtn = new Button { Content = "Check now" };
        checkBtn.Click += async (_, _) => await CheckUpdates(auto: false);
        hardware.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { autoUp, checkBtn } });

        hardware.Children.Add(Section("What Windows reports"));
        var rep = new List<(string k, string v, IBrush fg)>();
        if (data == null) rep.Add(("", "Waiting for the first reading.", Pal.Mute));
        else
        {
            rep.Add(("Motherboard", data.Board is { } bb ? $"{bb.Manufacturer} · {bb.Product}" : "unknown", Pal.Ink));
            rep.Add(("Graphics", string.Join("\n", data.Gpus), Pal.Ink));
            rep.Add(("Monitors", string.Join("\n", data.Mon.Select(m => $"{m.Name} ({m.Mfg} {m.Code}) on {m.Conn}")), Pal.Ink));
            rep.Add(("USB controllers", string.Join("\n", data.Roots.Select(r =>
                $"PCI {r.Pci}{(r.Ordinal > 1 ? " #" + r.Ordinal : "")} → {(Desk.RootController.TryGetValue(r.Id, out var ck) ? $"{ck} ({Desk.Controller(r.Id)})" : "not in the board profile")}")), Pal.Ink));
        }
        hardware.Children.Add(Rows([.. rep]));

        hardware.Children.Add(Section("Your own profiles"));
        hardware.Children.Add(T($"Profiles in {LayoutStore.ProfilesDir} are loaded too, and replace a built-in profile with the same id. The built-in ones are in the repo's profiles folder; profiles/README.md describes the format.", 15, Pal.Mute));
        var open = new Button { Content = "Open profiles folder", Margin = new Thickness(0, 8, 0, 0) };
        open.Click += (_, _) =>
        {
            Directory.CreateDirectory(LayoutStore.ProfilesDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = LayoutStore.ProfilesDir, UseShellExecute = true });
        };
        hardware.Children.Add(open);
        if (Desk.Catalog.Errors.Count > 0)
        {
            hardware.Children.Add(Pad(T("These profile files couldn't be loaded:", 15, Pal.Bad), 0, 12, 0, 4));
            foreach (var e in Desk.Catalog.Errors) hardware.Children.Add(Item(e, Pal.Bad));
        }
        buildingHardware = false;
    }

    /// <summary>The BIOS tab: read-only. No app can read or change firmware, so this compares what Windows sees with
    /// what the map's profiles promise, and names the firmware settings that explain the gaps.</summary>
    void BiosPage()
    {
        bios.Children.Clear();
        bios.Children.Add(T("BIOS setup", 24, semi: true));
        bios.Children.Add(Pad(T("Wire Mess can't read or change your BIOS. What it can do is compare what Windows sees right now with what the map's profiles promise, and name the firmware settings that explain the gaps. Check them in your board's firmware setup (usually Del or F2 at startup).", 15, Pal.Mute), 0, 6, 0, 12));
        var data = md.Data;
        if (data == null) { bios.Children.Add(T("Waiting for the first reading from Windows.", 15, Pal.Mute)); return; }
        void Para(string s, IBrush? c = null)
        {
            var p = T(s, 14, c ?? Pal.Mute);
            p.TextWrapping = TextWrapping.Wrap; p.MaxWidth = 900;
            bios.Children.Add(Pad(p, 0, 6, 0, 0));
        }
        bios.Children.Add(Section("This board"));
        bios.Children.Add(Rows([
            ("Firmware reports", data.Board is { } b ? $"{b.Manufacturer} {b.Product}" : "unknown", Pal.Ink),
            ("Board profile", Desk.Board is { } bp ? Desk.StripPc(bp.Name) + (bp.Unverified ? " — a family template: the port list is typical, not verified" : "") : "none", Pal.Ink),
        ]));
        bios.Children.Add(Section("USB controllers the firmware enables"));
        foreach (var r in data.Roots)
        {
            var ps = data.RootPorts.Where(p => p.RootId == r.Id).ToList();
            int u3 = ps.Count(p => p.Usb3), tc = ps.Count(p => p.TypeC), uc = ps.Count(p => p.UserConnectable);
            bios.Children.Add(T($"PCI {r.Pci}{(r.Ordinal > 1 ? " #" + r.Ordinal : "")} · {ps.Count} port{(ps.Count == 1 ? "" : "s")} ({uc} on the outside) · {u3} USB 3 · {tc} Type-C — {(Desk.RootController.TryGetValue(r.Id, out var ck) ? $"{ck} ({Desk.Controller(r.Id)})" : "not in the board profile")}", 14, Pal.Ink));
        }
        if (data.RootPorts.Count(p => p.Usb3) == 0) Para("No USB 3 ports anywhere. If this machine has blue or Type-C sockets, USB 3 / XHCI is probably switched off in firmware setup.", Pal.Warn);
        else Para("A rear socket missing from this list has its controller disabled in firmware, or the board profile maps the controllers wrong.", Pal.Mute);
        if (Desk.Ports.Values.Any(p => p.Node != null && p.Kind == "tb"))
            Para("Your board profile has Thunderbolt ports. If Thunderbolt devices don't appear in Windows, enable Thunderbolt / USB4 support (and wake-from-sleep) in firmware setup.", Pal.Mute);
        if (data.Gpus.Count > 0)
            Para("Graphics card present: enable Above 4G Decoding and Re-Size BAR so the CPU can use all of its memory.", Pal.Mute);
        if (Desk.Ports.Values.Any(p => p.Node != null && Desk.KindOf(p.Node) == "board" && p.Has("vout")) && data.Gpus.Count > 0)
            Para("Both the board's own video outputs and the graphics card are on the map: to run monitors on both at once, enable the CPU's iGPU (often called iGPU Multi-Monitor) in firmware setup.", Pal.Mute);
        Para("Memory: set the XMP or EXPO profile in firmware setup to reach the RAM's rated speed — Windows only shows the speed it's running at.", Pal.Mute);
    }

    /// <summary>The export dialog: id and name, a preview of what's included, then save to the user's profiles folder and reload.</summary>
    async Task ExportProfile(string slot)
    {
        var src = ProfileExport.Source(slot);
        if (src == null) return;
        if (Program.GenericDemo) { Toast("Exporting is off in the --generic demo, which saves nothing."); return; }
        var idBox = new TextBox { Text = ProfileExport.SuggestId(src, md.Data) };
        var nameBox = new TextBox { Text = src.Name };
        var preview = ProfileExport.Build(md, slot, idBox.Text!, src.Name);
        var body = new List<Control>
        {
            T("Saves this hardware as a profile in your profiles folder, with what you've taught the map. The app uses it straight away.", 14, Pal.Mute),
            T("Id (also the file name). Keep the suggested id to improve an existing profile; change it to save a new one.", 14, Pal.Mute), idBox,
            T("Name shown on the panel", 14, Pal.Mute), nameBox,
            Pad(T("What's in it", 15, semi: true), 0, 8, 0, 0),
        };
        body.AddRange(preview.Notes.Select(n => Item(n, Pal.Mute)));
        var where = T("", 13, Pal.Mute);
        void UpdateWhere()
        {
            var id = ProfileExport.Slug(idBox.Text ?? "");
            where.Text = $"Saved as {Path.Combine(LayoutStore.ProfilesDir, src.Kind + "s", id + ".json")}."
                + (ProfileExport.ReplacesBuiltIn(id) ? " That id belongs to a built-in profile: yours will be used instead of it." : "")
                + (File.Exists(Path.Combine(LayoutStore.ProfilesDir, src.Kind + "s", id + ".json")) ? " Your existing file with that id will be replaced." : "");
        }
        idBox.TextChanged += (_, _) => UpdateWhere();
        UpdateWhere();
        body.Add(where);
        var (i, _, _) = await Dialogs.Show(this, "Export as profile", body, [new("Cancel"), new("Export", true)]);
        if (i != 1) return;

        var newId = ProfileExport.Slug(idBox.Text ?? "");
        if (newId.Length == 0) { Toast("The id can't be empty."); return; }
        var res = ProfileExport.Build(md, slot, newId, string.IsNullOrWhiteSpace(nameBox.Text) ? src.Name : nameBox.Text.Trim());
        var path = ProfileExport.PathFor(LayoutStore.ProfilesDir, res.Profile);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, ProfileExport.ToJson(res.Profile));
        }
        catch (Exception e) { Toast("Couldn't save the profile: " + e.Message); return; }

        Desk.Catalog = Catalog.Load(LayoutStore.ProfilesDir);
        var oldId = src.Id;
        var kind = src.Kind;
        bool generic = Generic.Is(src);
        // point the slot at the new profile, so it's used even if another profile also matches this hardware
        Commit(l =>
        {
            var hw = l.hw ??= new HwSelection();
            if (kind == "board") hw.board = newId;
            else if (kind == "gpu") hw.gpu = newId;
            else if (hw.monitors != null) hw.monitors = [.. hw.monitors.Select(x => x == oldId ? newId : x)];
            else if (!generic && newId != oldId) hw.monitors = [.. Desk.Monitors.Select(m => m.Id == oldId ? newId : m.Id)];
        }, $"Saved profile {newId}");
    }

    // ---------------- checks, power, cables ----------------

    void Panels()
    {
        var W = md.W;
        var ws = Checks.Warnings(md, W);
        power.Children.Clear();
        var tot = new Dictionary<string, (int t, int budget)>();
        foreach (var (m, H) in Desk.Hubs)
        {
            var budget = H.Downs.Sum(s => Desk.Ports[s].Limit);
            var card = Card(H.Name.Contains("hub", StringComparison.OrdinalIgnoreCase) ? H.Name : H.Name + " hub");
            var ups = Checks.UpLinks(md, W, m).Select(l => { var h = H.Ups.Contains(l.A) ? l.B : l.A; var u = H.Ups.Contains(l.A) ? l.A : l.B; return $"{md.Pn(h)} → {Desk.Ports[u].Label}"; }).ToList();
            var powerSrc = W.Hubs.TryGetValue(m, out var seenHub) ? seenHub.Self ? "self-powered" : "bus-powered" : "not seen by Windows right now";
            card.Children.Add(T($"USB {(H.Usb2 ? "2.0" : "3")} hub, {powerSrc}. Upstream: {(ups.Count > 0 ? string.Join("; ", ups) : "none")}.", 14, Pal.Mute));
            int t = 0; double bw = 0;
            foreach (var s in H.Downs)
            {
                var ds = W.Devs.Where(x => x.Sock == s).ToList();
                var v = ds.Sum(x => x.Draw);
                t += v; bw += ds.Where(x => !x.Ss).Sum(x => x.Bw);
                var occ = W.Occ.GetValueOrDefault(s, []).Select(l => l.Dev?.Name ?? md.Pn(World.OtherEnd(l, s)) + (l.T == "hubup" ? " (hub)" : "")).ToList();
                card.Children.Add(Meter(Desk.Ports[s].DisplayLabel, v, Desk.Ports[s].Limit, occ.Count > 0 ? string.Join(", ", occ) : "empty"));
            }
            card.Children.Add(Meter("Hub total", t, budget, $"{t * 5 / 1000.0:0.0} W of {budget * 5 / 1000.0:0.0} W across its ports{(bw > 0 ? $" · USB 2 link ~{Math.Round(bw)} of 480 Mbps (estimate)" : "")}", true));
            tot[m] = (t, budget);
        }
        // one card per PC: ports on its board and case that have something in them
        foreach (var (pcName, pcNodes) in Desk.Pcs)
        {
            var pcCard = Card($"{pcName}: USB ports");
            if (pcName == Desk.MainPcName && W.Internal.Count > 0)
                pcCard.Children.Add(T($"Internal: {string.Join(", ", W.Internal.Select(x => x.Name))} ({W.Internal.Sum(x => x.Draw)} mA).", 14, Pal.Mute));
            int rows = 0;
            foreach (var p in Desk.Ports.Values.Where(p => p.Node != null && pcNodes.Contains(p.Node) && p.Limit > 0))
            {
                if (!W.Occ.TryGetValue(p.Id, out var ls)) continue;
                var v = W.Devs.Where(x => x.Sock == p.Id).Sum(x => x.Draw);
                pcCard.Children.Add(Meter((Desk.KindOf(p.Node) == "case" ? "Front " : "") + p.Label, v, p.Limit, string.Join(", ", ls.Select(l => md.Pn(World.OtherEnd(l, p.Id)) + (l.T == "hubup" ? " (hub)" : "")))));
                rows++;
            }
            if (rows == 0) pcCard.Children.Add(T("Nothing plugged in.", 14, Pal.Mute));
        }
        if (Desk.Computer != null)
        {
            var compNode = Desk.Computer.NodeId;
            var compCard = Card(Desk.Computer.Name);
            compCard.Children.Add(T("Cables as you've set them.", 14, Pal.Mute));
            foreach (var l in W.Links.Where(l => new[] { l.A, l.B }.Any(s => Desk.Ports.TryGetValue(s, out var p) && p.Node == compNode)))
            {
                var mp = Desk.Ports[l.A].Node == compNode ? l.A : l.B;
                var o = World.OtherEnd(l, mp);
                compCard.Children.Add(T($"{Desk.Ports[mp].DisplayLabel} → {md.Pn(o)}: {Capabilities.Of(md, l).Get("Power")?.Detail}", 14, Pal.Mute));
            }
        }

        int hubMa = tot.Values.Sum(x => x.t), hubBudget = tot.Values.Sum(x => x.budget);
        var issues = ws.Where(w => w.Lvl is Level.Bad or Level.Warn).ToList();
        if (!ws.Any(w => w.Lvl is Level.Bad or Level.Warn && w.Cat == Category.Power) && hubBudget > 0)
            ws.Add(new(Level.Ok, $"Hubs at {hubMa} of {hubBudget:N0} mA ({Math.Round(100.0 * hubMa / hubBudget)}%). No port over its limit.", Category.Power));
        // three cards side by side, one short line per finding
        warns.Children.Clear();
        var cols = new Grid { ColumnDefinitions = new("*,*,*"), Margin = new Thickness(0, 14, 0, 0) };
        int ci = 0;
        foreach (var (cat, blurb) in new[]
        {
            (Category.Data, "Links, bandwidth, interference"),
            (Category.Power, "Port and hub limits, charging"),
            (Category.Compatibility, "Cables, hubs, video paths"),
        })
        {
            var inCat = ws.Where(w => w.Cat == cat).OrderBy(w => w.Lvl).ToList();
            int n = inCat.Count(w => w.Lvl is Level.Bad or Level.Warn);
            var badge = new Border
            {
                CornerRadius = new CornerRadius(99), Padding = new Thickness(9, 1), VerticalAlignment = VerticalAlignment.Center,
                Background = n == 0 ? Pal.Rule : inCat.Any(w => w.Lvl == Level.Bad) ? Pal.Bad : Pal.Warn,
                Child = T(n == 0 ? "OK" : n.ToString(), 13, n == 0 ? Pal.Ok : Pal.Bg, true),
            };
            var head = new DockPanel();
            DockPanel.SetDock(badge, Dock.Right);
            head.Children.Add(badge);
            head.Children.Add(T(cat.ToString(), 18, Pal.Ink, true));
            var body = new StackPanel { Spacing = 9 };
            body.Children.Add(head);
            body.Children.Add(Pad(T(blurb, 13, Pal.Mute), 0, -6, 0, 4));
            if (inCat.Count == 0) body.Children.Add(T("Nothing to flag.", 14, Pal.Mute));
            foreach (var w in inCat)
            {
                var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = Pal.Level(w.Lvl), Margin = new Thickness(0, 6, 10, 0), VerticalAlignment = VerticalAlignment.Top };
                var line = new DockPanel();
                DockPanel.SetDock(dot, Dock.Left);
                line.Children.Add(dot);
                var txt = T(w.Msg, 14, w.Lvl == Level.Info ? Pal.Mute : Pal.Ink);
                txt.TextWrapping = TextWrapping.Wrap;
                line.Children.Add(txt);
                if (w.Focus != null)
                {
                    // the line is a link to where the problem is on the map
                    var go = T("›", 16, Pal.Mute);
                    go.VerticalAlignment = VerticalAlignment.Top;
                    DockPanel.SetDock(go, Dock.Right);
                    line.Children.Insert(0, go);
                    var hit = new Border { Child = line, Background = Brushes.Transparent, CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 3), Margin = new Thickness(-6, -3), Cursor = new Cursor(StandardCursorType.Hand) };
                    ToolTip.SetTip(hit, "Show on the map");
                    hit.PointerEntered += (_, _) => hit.Background = Pal.Body;
                    hit.PointerExited += (_, _) => hit.Background = Brushes.Transparent;
                    var target = w;
                    hit.PointerPressed += (_, _) => Locate(target);
                    body.Children.Add(hit);
                }
                else body.Children.Add(line);
            }
            var card = new Border
            {
                Background = Pal.Panel, BorderBrush = Pal.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14),
                Margin = new Thickness(ci == 0 ? 0 : 6, 0, ci == 2 ? 0 : 6, 0), VerticalAlignment = VerticalAlignment.Top, Child = body,
            };
            Grid.SetColumn(card, ci++);
            cols.Children.Add(card);
        }
        warns.Children.Add(cols);
        checksTab.Header = TabHeader("Checks", issues.Count, issues.Any(w => w.Lvl == Level.Bad) ? Pal.Bad : Pal.Warn);

        int bad = issues.Count(w => w.Lvl == Level.Bad);
        headline.Text = issues.Count == 0 ? "All clear" : bad > 0 ? $"{bad} to fix" + (issues.Count > bad ? $", {issues.Count - bad} to check" : "") : $"{issues.Count} to check";

        CableTable();
    }

    void CableTable()
    {
        cables.Children.Clear();
        cables.RowDefinitions.Clear();
        cables.ColumnDefinitions = new("2*,2.6*,2.6*,1.1*,1.1*,.7*,.9*,.8*,2.2*,96");
        string[] heads = ["Cable", "From", "To", "Data", "Video", "Audio", "Power", "Network", "Known from", ""];
        int row = 0;
        void Cell(Control c, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); cables.Children.Add(c); }
        cables.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < heads.Length; i++) { var h = T(heads[i], 13, Pal.Mute); h.Margin = new Thickness(0, 0, 10, 6); Cell(h, i); }
        foreach (var l in md.W.Links)
        {
            row++;
            cables.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var caps = Capabilities.Of(md, l);
            var line = new Border { BorderBrush = Pal.Rule, BorderThickness = new Thickness(0, 1, 0, 0) };
            Grid.SetColumnSpan(line, heads.Length); Cell(line, 0);
            var cells = new (string text, string? tip)[]
            {
                (Routing.Printed(md, l), null), (md.Pn(l.A) + (l.OkA ? "" : "  (guess)"), null), (md.Pn(l.B) + (l.OkB ? "" : "  (guess)"), null),
                (caps.Short("Data"), caps.Get("Data")?.Detail), (caps.Short("Video"), caps.Get("Video")?.Detail), (caps.Short("Audio"), caps.Get("Audio")?.Detail),
                (caps.Short("Power"), caps.Get("Power")?.Detail), (caps.Short("Network"), caps.Get("Network")?.Detail),
                (l.T switch { "man" => l.Src ?? "Added by you", "mdev" => "Added by you", "bt" => "Paired in Windows", _ => "Windows" }, null),
            };
            for (int i = 0; i < cells.Length; i++)
            {
                var tb = T(cells[i].text, 14, i == 8 || cells[i].text == "—" ? Pal.Mute : Pal.Ink);
                tb.Margin = new Thickness(0, 7, 10, 7);
                if (cells[i].tip != null) ToolTip.SetTip(tb, cells[i].tip);
                Cell(tb, i);
            }
            if (l.T == "man")
            {
                var rm = new Button { Content = "Remove", VerticalAlignment = VerticalAlignment.Center };
                var idx = l.I;
                rm.Click += (_, _) => Commit(ly => ly.cables.RemoveAt(idx), "Removed a cable");
                Cell(rm, 9);
            }
        }
    }

    /// <summary>A bordered card added to the power tab; returns the panel to fill.</summary>
    StackPanel Card(string title)
    {
        var s = new StackPanel { Spacing = 4 };
        s.Children.Add(T(title, 17, semi: true));
        power.Children.Add(new Border
        {
            Width = 470, Margin = new Thickness(0, 0, 20, 20), Padding = new Thickness(18, 16), VerticalAlignment = VerticalAlignment.Top,
            BorderBrush = Pal.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = s,
        });
        return s;
    }

    static Control Meter(string label, int v, int lim, string who, bool total = false)
    {
        double pc = lim > 0 ? (double)v / lim : 0;
        var col = pc > 1 ? Pal.Bad : pc > .8 ? Pal.Warn : Pal.Ok;
        var g = new Grid { ColumnDefinitions = new("110,*,110"), Margin = new Thickness(0, total ? 8 : 4, 0, 0) };
        var a = T(label, 14, semi: total);
        var track = new Border { Height = 10, CornerRadius = new CornerRadius(5), Background = Pal.Panel, BorderBrush = Pal.Rule, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
        var fill = new Border { Background = col, CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left };
        track.Child = fill;
        track.SizeChanged += (_, e) => fill.Width = Math.Max(0, Math.Min(1, pc) * (e.NewSize.Width - 2));
        var n = T($"{v} / {lim} mA", 14, semi: total); n.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(track, 1); Grid.SetColumn(n, 2);
        g.Children.Add(a); g.Children.Add(track); g.Children.Add(n);
        return new StackPanel { Children = { g, T(who, 13, Pal.Mute) } };
    }

    // ---------------- changes ----------------

    async Task Propose(Proposal p)
    {
        var ev = Checks.Evaluate(md, p);
        if (ev.Apply == null && ev.Blk.Count == 0) return;
        var (apply, ok) = await ConfirmChange(this, ev);
        if (apply) Commit(l => ev.Apply!(l, ok), $"{ev.Title}: {ev.From} → {ev.To}");
        else map.InvalidateVisual();
    }

    async Task ConfirmGuess(Link l, string end)
    {
        var s = end == "a" ? l.A : l.B;
        var other = World.OtherEnd(l, s);
        var (i, _, _) = await Dialogs.Show(this, "Confirm this socket", [T($"Is the cable from {md.Pn(other)} plugged into {md.Pn(s)}?"), T("If not, cancel and drag the cable end onto the right socket.", 14, Pal.Mute)],
            [new("Cancel"), new("Yes, that's where it is", true)]);
        if (i != 1) return;
        var keys = l.Mon != null && md.W.Hubs.TryGetValue(l.Mon, out var hs) ? hs.Keys.ToList() : [];
        Commit(ly =>
        {
            switch (l.T)
            {
                case "man": if (end == "a") ly.cables[l.I].okA = true; else ly.cables[l.I].okB = true; break;
                // the guessed value may be a profile default that isn't in the layout yet, so write it rather than flip a flag
                case "hubup": if (end == "b") ly.hubUp[l.Mon!] = new MapEntry { s = l.B, ok = true }; else foreach (var k in keys) ly.portMap[k] = new MapEntry { s = l.A, ok = true }; break;
                case "dev": ly.portMap[l.Dev!.Key!] = new MapEntry { s = l.Dev.Sock!, ok = true }; break;
                case "mdev": ly.devs[l.Dev!.Idx].ok = true; break;
            }
        }, "Confirmed " + md.Pn(s));
    }

    /// <summary>Puts hardware with its own ports on the map from a profile: a device, a monitor, another PC, or the computer.</summary>
    async Task AddDevice()
    {
        var kinds = new (string kind, string label)[]
        {
            ("device", "Device: single-board computer, hub, dock, USB switch"), ("hub", "USB hub: describe your own (ports, power, cable)"), ("monitor", "Monitor"),
            ("pc", "PC: another desktop, from its motherboard"), ("computer", "Computer: laptop or mini-PC (replaces the current one)"),
        };
        var kindBox = new ComboBox { ItemsSource = kinds.Select(k => k.label).ToList(), SelectedIndex = 0, MinWidth = 420 };
        var modelLabel = T("Model", 14, Pal.Mute);
        var modelBox = new ComboBox { MinWidth = 420 };
        var note = T("", 13, Pal.Mute);
        note.TextWrapping = TextWrapping.Wrap; note.MaxWidth = 460;
        // PC only: a name, plus an optional graphics card and case
        int pcCount = (md.Lay.hw?.pcs?.Count ?? 0) + 2;
        var nameLabel = T("Name", 14, Pal.Mute);
        var nameBox = new TextBox { Text = $"PC {pcCount}", MinWidth = 420 };
        var gpus = Desk.Catalog.OfKind("gpu").ToList();
        var cases = Desk.Catalog.OfKind("case").ToList();
        var gpuLabel = T("Graphics card", 14, Pal.Mute);
        var gpuBox = new ComboBox { ItemsSource = new[] { "None" }.Concat(gpus.Select(g => g.Name)).ToList(), SelectedIndex = 0, MinWidth = 420 };
        var caseLabel = T("Case front panel", 14, Pal.Mute);
        var caseBox = new ComboBox { ItemsSource = new[] { "None" }.Concat(cases.Select(c => c.Name)).ToList(), SelectedIndex = 0, MinWidth = 420 };
        Control[] pcOnly = [gpuLabel, gpuBox, caseLabel, caseBox];
        // USB hub only: its ports, upstream connector, power, and optionally which hub Windows sees it as
        NumericUpDown Count(int v) => new() { Value = v, Minimum = 0, Maximum = 10, Increment = 1, FormatString = "0", Width = 130 };
        var cCount = Count(2); var a3Count = Count(2); var a2Count = Count(0);
        var counts = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children = { T("USB-C", 14, Pal.Mute), cCount, T("USB-A 3", 14, Pal.Mute), a3Count, T("USB-A 2", 14, Pal.Mute), a2Count },
        };
        foreach (var c in counts.Children) c.VerticalAlignment = VerticalAlignment.Center;
        var countsLabel = T("Downstream ports (where devices plug in)", 14, Pal.Mute);
        var upLabel = T("Connects to the computer by", 14, Pal.Mute);
        var upBox = new ComboBox { ItemsSource = HubBuilder.Upstreams.Select(u => u.Label).ToList(), SelectedIndex = 0, MinWidth = 420 };
        var powered = new CheckBox { Content = "Has its own power supply (a powered hub)" };
        var liveHubs = md.W.Devs.Concat(md.W.Tray).Where(d => d.IsHub && !d.Manual && d.HubFor == null).ToList();
        var seenLabel = T("Windows sees it as", 14, Pal.Mute);
        var seenBox = new ComboBox
        {
            MinWidth = 420, SelectedIndex = 0,
            ItemsSource = new[] { "Not now (drag it onto the hub's ▲ port later)" }
                .Concat(liveHubs.Select(d => $"{d.Name} ({string.Join(" + ", d.Vps.DefaultIfEmpty(d.Vp))}){(d.Sock != null ? " in " + md.Pn(d.Sock) : ", not placed")}")).ToList(),
        };
        Control[] hubOnly = [countsLabel, counts, upLabel, upBox, powered, seenLabel, seenBox];
        List<Profile> models = [];
        string Kind() => kinds[Math.Max(0, kindBox.SelectedIndex)].kind;
        void Fill()
        {
            var k = Kind();
            foreach (var c in hubOnly) c.IsVisible = k == "hub";
            nameLabel.IsVisible = nameBox.IsVisible = k is "pc" or "hub";
            modelLabel.IsVisible = modelBox.IsVisible = k != "hub";
            if (k == "hub")
            {
                foreach (var c in pcOnly) c.IsVisible = false;
                if (nameBox.Text == $"PC {pcCount}") nameBox.Text = "USB hub";
                note.Text = "Saved as your own profile, so it's there next time. Windows can't tell which socket is which hub port: drag a device to the socket it's really in and the map remembers.";
                return;
            }
            if (nameBox.Text == "USB hub") nameBox.Text = $"PC {pcCount}";
            models = [.. Desk.Catalog.OfKind(k == "pc" ? "board" : k).Where(m => !Generic.Is(m))];
            modelLabel.Text = k == "pc" ? "Motherboard" : "Model";
            modelBox.ItemsSource = models.Select(m => m.Name.Replace("PC · ", "") + (m.Unverified ? "  (layout not verified)" : "")).ToList();
            modelBox.SelectedIndex = models.Count > 0 ? 0 : -1;
            foreach (var c in pcOnly) c.IsVisible = k == "pc";
            note.Text = models.Count == 0 ? "No profiles of this kind yet."
                : k == "pc" ? "Adds a second computer next to this one. Your own PC's board stays as it is."
                : models.Any(m => m.Unverified) ? "“Layout not verified”: right ports from the spec sheet, positions approximate." : "";
        }
        kindBox.SelectionChanged += (_, _) => Fill();
        Fill();
        var (i, _, _) = await Dialogs.Show(this, "Add a device",
            [T("Adds hardware with its own ports to the map. Windows can't see what's plugged into another computer, so those cables are drawn as you set them.", 14, Pal.Mute),
             T("Type", 14, Pal.Mute), kindBox, nameLabel, nameBox, modelLabel, modelBox, gpuLabel, gpuBox, caseLabel, caseBox,
             countsLabel, counts, upLabel, upBox, powered, seenLabel, seenBox, note],
            [new("Cancel"), new("Add", true)]);
        if (i != 1) return;
        if (Kind() == "hub")
        {
            int nc = (int)(cCount.Value ?? 0), na3 = (int)(a3Count.Value ?? 0), na2 = (int)(a2Count.Value ?? 0);
            if (nc + na3 + na2 == 0) { Toast("A hub needs at least one downstream port."); return; }
            var hp = HubBuilder.Build(nameBox.Text ?? "", nc, na3, na2, HubBuilder.Upstreams[Math.Max(0, upBox.SelectedIndex)].Key, powered.IsChecked == true, Desk.Catalog.Profiles.Keys);
            var hpath = ProfileExport.PathFor(LayoutStore.ProfilesDir, hp);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(hpath)!);
                File.WriteAllText(hpath, ProfileExport.ToJson(hp));
            }
            catch (Exception ex) { Toast("Couldn't save the hub profile: " + ex.Message); return; }
            Desk.Catalog = Catalog.Load(LayoutStore.ProfilesDir);
            var seen = seenBox.SelectedIndex > 0 ? liveHubs[seenBox.SelectedIndex - 1] : null;
            Commit(l =>
            {
                var hw = l.hw ??= new HwSelection();
                (hw.devices ??= []).Add(hp.Id);
                if (seen != null)
                {
                    foreach (var vp in seen.Vps.DefaultIfEmpty(seen.Vp)) l.hubIdent[vp] = hp.NodeId;
                    l.hubUp[hp.NodeId] = new MapEntry { s = hp.Hub!.Ups[0], ok = true };
                }
            }, seen != null ? $"Added {hp.Name}: {seen.Name} is now shown on its ports" : $"Added {hp.Name}: drag its hub onto its ▲ port to link it");
            return;
        }
        if (modelBox.SelectedIndex < 0) return;
        var prof = models[modelBox.SelectedIndex];
        var id = prof.Id;
        var kind = Kind();
        var pcName = string.IsNullOrWhiteSpace(nameBox.Text) ? $"PC {pcCount}" : nameBox.Text.Trim();
        Commit(l =>
        {
            var hw = l.hw ??= new HwSelection();
            switch (kind)
            {
                case "device":
                    hw.devices ??= [];
                    var n = 1;
                    while (hw.devices.Contains(n == 1 ? id : $"{id}#{n}")) n++;
                    hw.devices.Add(n == 1 ? id : $"{id}#{n}");
                    break;
                case "monitor":
                    hw.monitors = [.. (hw.monitors ?? Desk.Monitors.Where(m => !Generic.Is(m)).Select(m => m.Id)), id];
                    break;
                case "pc":
                    (hw.pcs ??= []).Add(new PcSelection
                    {
                        name = pcName, board = id,
                        gpu = gpuBox.SelectedIndex > 0 ? gpus[gpuBox.SelectedIndex - 1].Id : null,
                        @case = caseBox.SelectedIndex > 0 ? cases[caseBox.SelectedIndex - 1].Id : null,
                    });
                    break;
                case "computer": hw.computer = id; hw.laptop = null; break;
            }
        }, kind == "pc" ? $"Added {pcName}" : $"Added {prof.Name.Replace("PC · ", "")}");
    }
    async Task AddPeripheral()
    {
        var name = new TextBox { PlaceholderText = "e.g. Headphones", MaxLength = 30 };
        var kind = new ComboBox { ItemsSource = new[] { "USB 2 plug", "USB 3 plug", "3.5 mm plug" }, SelectedIndex = 0, MinWidth = 200 };
        var mA = new NumericUpDown { Minimum = 0, Maximum = 5000, Increment = 10, FormatString = "0" };
        var bw = new NumericUpDown { Minimum = 0, Maximum = 480, Increment = 10, FormatString = "0" };
        var iconItems = new List<string> { "Automatic (from the name)" };
        iconItems.AddRange(Icons.Known.Select(k => k.Label));
        var iconBox = new ComboBox { ItemsSource = iconItems, SelectedIndex = 0, MinWidth = 200 };
        var (i, _, _) = await Dialogs.Show(this, "Add a peripheral",
            [T("A single-plug thing Windows can't see: headphones, a charger-only cable, a mouse on the laptop. It goes to the “not placed” tray; drag it onto its socket. For hardware with its own ports (a Raspberry Pi, a hub, a monitor), use Add a device.", 14, Pal.Mute),
             T("Name", 14, Pal.Mute), name, T("Plug", 14, Pal.Mute), kind, T("Declared power (mA, optional)", 14, Pal.Mute), mA, T("USB 2 bandwidth (Mbps, optional)", 14, Pal.Mute), bw, T("Pill icon", 14, Pal.Mute), iconBox],
            [new("Cancel"), new("Add", true)]);
        if (i != 1) return;
        var n = string.IsNullOrWhiteSpace(name.Text) ? "New device" : name.Text.Trim();
        var k = kind.SelectedIndex switch { 1 => "plug3", 2 => "plugJ", _ => "plug2" };
        string? icon = iconBox.SelectedIndex <= 0 ? null : Icons.Known[iconBox.SelectedIndex - 1].Id;
        Commit(ly => ly.devs.Add(new ManualDev { id = "u" + DateTime.Now.Ticks.ToString("x"), name = n, kind = k, mA = (double)(mA.Value ?? 0), bw = (double)(bw.Value ?? 0), ok = true, icon = icon }), $"Added {n}: drag it onto its socket");
    }

    void Commit(Action<Layout> change, string message)
    {
        history.Push(Model.Clone(md.Lay));
        var l2 = Model.Clone(md.Lay);
        change(l2);
        md.Lay = l2;
        Save();
        map.Sel = null;
        Refresh();
        Toast(message, true);
    }

    void Undo()
    {
        if (history.Count == 0) return;
        md.Lay = history.Pop();
        Save();
        map.Sel = null;
        Refresh();
        Toast("Undone");
    }

    void Save()
    {
        if (Program.GenericDemo) return;
        try { LayoutStore.Save(md.Lay); }
        catch (Exception e) { Toast("Couldn't save the layout: " + e.Message); }
    }

    void Toast(string msg, bool withUndo = false)
    {
        var row = new DockPanel();
        var box = new Border { Background = Pal.Ink, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10), Child = row };
        if (withUndo)
        {
            var u = new Button { Content = "Undo", Foreground = Pal.Bg, Background = Brushes.Transparent, BorderBrush = Pal.Bg, BorderThickness = new Thickness(1), Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(10, 2) };
            u.Click += (_, _) => { Undo(); toasts.Children.Remove(box); };
            DockPanel.SetDock(u, Dock.Right);
            row.Children.Add(u);
        }
        row.Children.Add(T(msg, 15, Pal.Bg));
        toasts.Children.Insert(0, box);
        while (toasts.Children.Count > 4) toasts.Children.RemoveAt(toasts.Children.Count - 1);
        DispatcherTimer.RunOnce(() => toasts.Children.Remove(box), TimeSpan.FromSeconds(6));
    }

    // ---------------- updates ----------------

    async Task CheckUpdates(bool auto)
    {
        try
        {
            var info = await Updater.Check();
            if (info == null) { if (!auto) Toast("Couldn't reach GitHub."); return; }
            if (!Updater.IsNewer(info)) { if (!auto) Toast($"You're on the newest release: {info.Tag}"); return; }
            updateInfo = info;
            updateBtn.Content = "Update " + info.Tag;
            if (auto)
            {
                if (Updater.Dismissed(info.Tag)) return;
                updateBtn.IsVisible = true;
                Toast("Wire Mess " + info.Tag + " is out — click " + updateBtn.Content + " when ready.");
            }
            else await ShowUpdateDialog(info);
        }
        catch (Exception e) { if (!auto) Toast("Update check failed: " + e.Message); }
    }

    /// <summary>Its own window, not Dialogs.Show: that one closes on the first button, but this one needs to keep going through the download.</summary>
    async Task ShowUpdateDialog(Updater.Info info)
    {
        var notes = new TextBox { Text = info.Notes.Length > 0 ? info.Notes : "No release notes.", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 220 };
        var bar = new ProgressBar { Minimum = 0, Maximum = 100, IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
        var status = T("", 14, Pal.Mute);
        var later = new Button { Content = "Later", MinHeight = 40, Padding = new Thickness(16, 8) };
        var go = new Button { Content = "Download and update", MinHeight = 40, Padding = new Thickness(16, 8) };
        go.Classes.Add("accent");
        var w = new Window
        {
            Title = "Update available", Width = 620, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Pal.Bg, ShowInTaskbar = false,
        };
        var stack = new StackPanel { Margin = new Thickness(24, 20), Spacing = 6 };
        stack.Children.Add(T($"Release {info.Tag}", 20, semi: true));
        stack.Children.Add(T($"Wire Mess {Updater.Version} gets replaced by {info.Tag}{(info.Published is string p && DateTime.TryParse(p, out var dt) ? ", released " + dt.ToString("yyyy-MM-dd") : "")}.", 15, Pal.Mute));
        stack.Children.Add(T("Release notes", 14, Pal.Mute, semi: true));
        stack.Children.Add(notes);
        stack.Children.Add(bar);
        stack.Children.Add(status);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new Thickness(0, 14, 0, 0) };
        later.Click += (_, _) => { Updater.Skip(info.Tag); w.Close(); };
        go.Click += async (_, _) =>
        {
            later.IsEnabled = false;
            go.IsEnabled = false;
            bar.IsVisible = true;
            bar.IsIndeterminate = true;
            status.Text = "Downloading…";
            try
            {
                var file = await Updater.Download(info, new Progress<double>(v => { bar.IsIndeterminate = false; bar.Value = v; status.Text = $"Downloading… {v:0}%"; }));
                status.Text = "Swapping in the new version…";
                w.Close();
                Updater.InstallAndRestart(file);
            }
            catch (Exception e)
            {
                bar.IsVisible = false;
                status.Text = "Couldn't update: " + e.Message;
                go.IsEnabled = true;
                later.IsEnabled = true;
            }
        };
        row.Children.Add(later);
        row.Children.Add(go);
        stack.Children.Add(row);
        w.Content = new ScrollViewer { Content = stack, MaxHeight = 760 };
        updateBtn.IsVisible = true;
        await w.ShowDialog(this);
    }
}
