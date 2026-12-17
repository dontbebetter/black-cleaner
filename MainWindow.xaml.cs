using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BlackCleaner.Services;

namespace BlackCleaner;

public partial class MainWindow : Window
{
    private readonly CleanerService _svc = new();
    private CancellationTokenSource? _cts;
    private bool _busy;
    private string _filter = "";
    private ICollectionView? _view;

    public ObservableCollection<CleanCategory> Categories { get; } = new();

    private readonly StartupService _startup = new();
    public ObservableCollection<StartupItem> StartupItems { get; } = new();
    private bool _startupLoaded;
    private const string DeepCleanArg = "--deepclean=";
    private readonly bool _deepClean;

    // animated count-up value shown in the ring
    public static readonly DependencyProperty DisplayBytesProperty =
        DependencyProperty.Register(nameof(DisplayBytes), typeof(double), typeof(MainWindow),
            new PropertyMetadata(0.0, OnDisplayBytesChanged));

    public double DisplayBytes
    {
        get => (double)GetValue(DisplayBytesProperty);
        set => SetValue(DisplayBytesProperty, value);
    }

    private static void OnDisplayBytesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MainWindow w)
            w.TxtTotal.Text = Format.Size((long)(double)e.NewValue);
    }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        foreach (var c in _svc.BuildCategories())
            Categories.Add(c);

        var cvs = (CollectionViewSource)FindResource("CatView");
        cvs.Source = Categories;          // creates the view synchronously
        _view = cvs.View;
        _view.Filter = FilterCategory;

        LoadLogo();
        LoadWindowIcon();
        StartupList.ItemsSource = StartupItems;

        if (CleanerService.IsAdmin())
        {
            AdminBadge.Visibility = Visibility.Visible;
            BtnAdmin.Visibility = Visibility.Collapsed;
        }

        // Relaunched as admin for a deep clean? The argument lists the categories the user had selected.
        var deepArg = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith(DeepCleanArg, StringComparison.OrdinalIgnoreCase));
        _deepClean = deepArg is not null;
        if (deepArg is not null)
        {
            var ids = deepArg[DeepCleanArg.Length..].Split(',');
            foreach (var c in Categories) c.IsSelected = ids.Contains(c.Id);
        }

        Loaded += async (_, _) =>
        {
            SetRing(0);
            UpdateDisk();
            await ScanAsync();
            if (_deepClean)
                await RunCleanAsync(confirm: false, offerElevate: false);
        };
    }

    // ---------------- logo ----------------
    private void LoadLogo()
    {
        // 1) embedded logo (shipped inside the exe) — always available
        try
        {
            var emb = new BitmapImage();
            emb.BeginInit();
            emb.CacheOption = BitmapCacheOption.OnLoad;
            emb.UriSource = new Uri("pack://application:,,,/Assets/logo.png", UriKind.Absolute);
            emb.EndInit();
            emb.Freeze();
            LogoBrush.ImageSource = emb;
            LogoBadge.Visibility = Visibility.Visible;
            LogoBadgeFallback.Visibility = Visibility.Collapsed;
            // a user-dropped logo next to the exe still overrides below
        }
        catch { /* fall through to disk / fallback badge */ }

        // 2) optional override: a logo file the user drops in an Assets folder next to the exe
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "Assets");
            if (!Directory.Exists(dir)) return;

            string[] names = { "logo.png", "logo.webp", "logo.jpg", "logo.jpeg", "logo.ico", "logo.bmp", "logo.gif",
                               "noname.png", "noname.webp", "noname.jpg", "no-name.png" };
            string? found = names.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists)
                            ?? Directory.EnumerateFiles(dir)
                                   .FirstOrDefault(f => f.Contains("logo", StringComparison.OrdinalIgnoreCase)
                                                     || f.Contains("name", StringComparison.OrdinalIgnoreCase));
            if (found is null) return;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(found, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            LogoBrush.ImageSource = bmp;
            LogoBadge.Visibility = Visibility.Visible;
            LogoBadgeFallback.Visibility = Visibility.Collapsed;
        }
        catch { /* keep the fallback badge */ }
    }

    private void LoadWindowIcon()
    {
        // embedded icon first (works from the single-file exe), disk as fallback
        try
        {
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/appicon.ico", UriKind.Absolute),
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return;
        }
        catch { /* try disk */ }

        try
        {
            var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "appicon.ico");
            if (File.Exists(ico))
                Icon = BitmapFrame.Create(new Uri(ico, UriKind.Absolute),
                    BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        catch { /* no icon */ }
    }

    // ---------------- ring ----------------
    private void SetRing(double fraction)
    {
        const double size = 150, thickness = 11;
        double r = (size - thickness) / 2.0;
        double cx = size / 2.0, cy = size / 2.0;

        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction <= 0.001) { RingProgress.Data = null; return; }
        if (fraction >= 0.999) { RingProgress.Data = new EllipseGeometry(new Point(cx, cy), r, r); return; }

        double startAngle = -90.0;
        double endAngle = startAngle + fraction * 360.0;
        Point Pt(double deg)
        {
            double rad = deg * Math.PI / 180.0;
            return new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
        }

        var fig = new PathFigure { StartPoint = Pt(startAngle) };
        fig.Segments.Add(new ArcSegment(
            Pt(endAngle), new Size(r, r), 0,
            fraction > 0.5, SweepDirection.Clockwise, true));
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        RingProgress.Data = geo;
    }

    private void AnimateRing(double to)
    {
        var from = _ringValue;
        _ringValue = to;
        var start = DateTime.Now;
        var dur = TimeSpan.FromMilliseconds(500);
        CompositionTarget.Rendering -= RingTick;
        _ringFrom = from; _ringTo = to; _ringStart = start; _ringDur = dur;
        CompositionTarget.Rendering += RingTick;
    }
    private double _ringValue, _ringFrom, _ringTo;
    private DateTime _ringStart;
    private TimeSpan _ringDur;
    private void RingTick(object? s, EventArgs e)
    {
        double t = (DateTime.Now - _ringStart).TotalMilliseconds / _ringDur.TotalMilliseconds;
        if (t >= 1) { SetRing(_ringTo); CompositionTarget.Rendering -= RingTick; return; }
        double eased = 1 - Math.Pow(1 - t, 3);
        SetRing(_ringFrom + (_ringTo - _ringFrom) * eased);
    }

    // ---------------- filter ----------------
    private bool FilterCategory(object o)
        => _filter.Length == 0 || (o is CleanCategory c && c.Group == _filter);

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb) _filter = rb.Tag as string ?? "";
        _view?.Refresh();
    }

    // ---------------- page navigation ----------------
    private void OnPageChanged(object sender, RoutedEventArgs e)
    {
        // Checked can fire during InitializeComponent before these exist
        if (CleanerPage is null || StartupPage is null || FilterSection is null) return;

        bool showStartup = NavStartup.IsChecked == true;
        CleanerPage.Visibility = showStartup ? Visibility.Collapsed : Visibility.Visible;
        StartupPage.Visibility = showStartup ? Visibility.Visible : Visibility.Collapsed;
        FilterSection.Visibility = showStartup ? Visibility.Collapsed : Visibility.Visible;

        if (showStartup && !_startupLoaded) LoadStartup();
    }

    // ---------------- startup manager ----------------
    private void LoadStartup()
    {
        StartupItems.Clear();
        foreach (var it in _startup.List()) StartupItems.Add(it);
        _startupLoaded = true;
        UpdateStartupSummary();
        SetStartupStatus(
            StartupItems.Count == 0 ? "No startup entries found" : $"{StartupItems.Count} startup entries found",
            (Color)FindResource("cMuted"));
    }

    private void OnRefreshStartup(object sender, RoutedEventArgs e) => LoadStartup();

    private void OnStartupToggle(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton tb || tb.DataContext is not StartupItem it) return;

        bool desired = tb.IsChecked == true; // two-way binding already set it.Enabled
        bool ok = _startup.SetEnabled(it, desired);
        if (!ok)
        {
            it.Enabled = !desired; // revert — updates the switch via binding
            SetStartupStatus($"Couldn't change \"{it.Name}\" — try \"Run as admin\"", (Color)FindResource("cWarn"));
            return;
        }

        UpdateStartupSummary();
        SetStartupStatus(
            desired ? $"Enabled \"{it.Name}\"" : $"Disabled \"{it.Name}\" — won't start with Windows",
            (Color)FindResource("cGood"));
    }

    private void UpdateStartupSummary()
    {
        int total = StartupItems.Count;
        int on = StartupItems.Count(i => i.Enabled);
        TxtStartupHead.Text = total == 0
            ? "No startup apps found"
            : $"{on} of {total} apps start with Windows";
    }

    private void SetStartupStatus(string text, Color dot)
    {
        TxtStartupStatus.Text = text;
        StartupDot.Background = new SolidColorBrush(dot);
    }

    // ---------------- window chrome ----------------
    private void OnMinimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object s, RoutedEventArgs e) { _cts?.Cancel(); Close(); }

    private void OnRunAsAdmin(object s, RoutedEventArgs e) => RelaunchAsAdmin(null);

    private void RelaunchAsAdmin(string? arg)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            if (!string.IsNullOrEmpty(arg)) psi.Arguments = arg;
            Process.Start(psi);
            _cts?.Cancel();
            Application.Current.Shutdown();
        }
        catch { /* user cancelled UAC */ }
    }

    // ---------------- selection ----------------
    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy) return;
        if (sender is FrameworkElement { Tag: CleanCategory cat })
            cat.IsSelected = !cat.IsSelected;
    }

    private void OnSelectAll(object s, RoutedEventArgs e)
    {
        foreach (var c in Categories) c.IsSelected = true;
    }

    private void OnSelectNone(object s, RoutedEventArgs e)
    {
        foreach (var c in Categories) c.IsSelected = false;
    }

    // ---------------- scan ----------------
    private async void OnScan(object s, RoutedEventArgs e) => await ScanAsync();

    private async Task ScanAsync()
    {
        if (_busy) return;
        _busy = true;
        _cts = new CancellationTokenSource();

        SetStatus("Scanning your PC …", (Color)FindResource("cAccent"));
        TxtTotalLabel.Text = "scanning";
        Bar.Visibility = Visibility.Visible;
        Bar.IsIndeterminate = false;
        Bar.Value = 0;
        TxtFreed.Text = "";
        BtnScan.IsEnabled = false;
        BtnClean.IsEnabled = false;
        TxtTotal.Text = "—";
        DisplayBytes = 0;
        SetRing(0); _ringValue = 0;

        foreach (var c in Categories) { c.SizeBytes = 0; c.FileCount = 0; c.Scanned = false; }

        var list = Categories.ToList();
        int done = 0;
        var progress = new Progress<CleanCategory>(_ =>
        {
            done++;
            double f = (double)done / list.Count;
            Bar.Value = f;
            AnimateRing(f);
        });

        try
        {
            await _svc.ScanAsync(list, progress, _cts.Token);

            long total = Categories.Sum(c => c.SizeBytes);
            int files = Categories.Sum(c => c.FileCount);
            int cats = Categories.Count(c => c.HasData);

            AnimateRing(total > 0 ? 1 : 0);
            AnimateCountUp(total);
            TxtTotalLabel.Text = total > 0 ? "junk found" : "clean";
            TxtStatFiles.Text = $"{files:N0}";
            TxtStatCats.Text = $"{cats}";

            TxtHeadline.Text = total > 0
                ? $"{Format.Size(total)} of junk found"
                : "Your PC is already clean";
            TxtSubline.Text = total > 0
                ? $"Found junk in {cats} {(cats == 1 ? "category" : "categories")} · {files:N0} files"
                : "Nothing to remove right now 🖤";

            SetStatus(total > 0 ? "Scan complete — ready to clean" : "Scan complete — all clean!",
                      total > 0 ? (Color)FindResource("cGood") : (Color)FindResource("cMuted"));
            BtnClean.IsEnabled = total > 0;
        }
        catch (OperationCanceledException) { SetStatus("Scan cancelled", (Color)FindResource("cMuted")); }
        finally
        {
            Bar.Visibility = Visibility.Collapsed;
            BtnScan.IsEnabled = true;
            _busy = false;
        }
    }

    private void AnimateCountUp(long targetBytes)
    {
        var anim = new DoubleAnimation(0, targetBytes, TimeSpan.FromMilliseconds(700))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        BeginAnimation(DisplayBytesProperty, anim);
    }

    // ---------------- clean ----------------
    private async void OnClean(object s, RoutedEventArgs e) => await RunCleanAsync(confirm: true, offerElevate: true);

    private async Task RunCleanAsync(bool confirm, bool offerElevate)
    {
        if (_busy) return;

        var selected = Categories.Where(c => c.IsSelected).ToList();
        if (selected.Count == 0)
        {
            if (confirm) SetStatus("Nothing selected", (Color)FindResource("cWarn"));
            return;
        }

        if (confirm)
        {
            long expected = selected.Sum(c => c.SizeBytes);
            int withData = selected.Count(c => c.HasData);
            var ok = MessageBox.Show(
                $"Clean {withData} categor{(withData == 1 ? "y" : "ies")} and free about {Format.Size(expected)}?\n\n" +
                "Only safe cache and temporary files are removed.",
                "Black Cleaner", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ok != MessageBoxResult.Yes) return;
        }

        _busy = true;
        _cts = new CancellationTokenSource();
        BtnScan.IsEnabled = false;
        BtnClean.IsEnabled = false;
        Bar.Visibility = Visibility.Visible;
        Bar.Value = 0;
        SetStatus("Cleaning …", (Color)FindResource("cAccent"));
        TxtTotalLabel.Text = "cleaning";

        var progress = new Progress<(string log, double pct)>(p =>
        {
            Bar.Value = p.pct;
            SetRing(1 - p.pct);
            if (!string.IsNullOrWhiteSpace(p.log)) SetStatus(p.log, (Color)FindResource("cAccent"));
        });

        try
        {
            var r = await _svc.CleanAsync(selected, progress, _cts.Token);

            long remaining = Categories.Sum(c => c.SizeBytes);
            int files = Categories.Sum(c => c.FileCount);
            int cats = Categories.Count(c => c.HasData);

            AnimateRing(remaining > 0 ? 1 : 0);
            AnimateCountUp(remaining);
            TxtTotalLabel.Text = remaining == 0 ? "clean" : remaining > r.InUseBytes ? "junk left" : "in use";
            TxtStatFiles.Text = $"{files:N0}";
            TxtStatCats.Text = $"{cats}";
            TxtHeadline.Text = $"{Format.Size(r.FreedBytes)} freed up";

            // honest breakdown: freed now · scheduled for restart · still in use
            if (r.ScheduledFiles > 0)
                TxtSubline.Text = $"{Format.Size(r.ScheduledBytes)} in use — will be removed on next restart 🔄";
            else if (r.InUseFiles > 0)
                TxtSubline.Text = CleanerService.IsAdmin()
                    ? $"{Format.Size(r.InUseBytes)} is open in running apps — close them & scan again"
                    : $"{Format.Size(r.InUseBytes)} is in use — run as admin to remove it on restart";
            else
                TxtSubline.Text = "All selected junk removed 🖤";

            SetStatus($"Done! {Format.Size(r.FreedBytes)} freed", (Color)FindResource("cGood"));
            var parts = new System.Collections.Generic.List<string> { $"✓ {Format.Size(r.FreedBytes)} freed" };
            if (r.ScheduledFiles > 0) parts.Add($"{Format.Size(r.ScheduledBytes)} on restart");
            if (r.InUseFiles > 0) parts.Add($"{r.InUseFiles} in use");
            TxtFreed.Text = string.Join("  ·  ", parts);
            FlashFreed();
            UpdateDisk();
            BtnClean.IsEnabled = remaining > 0;

            if (_deepClean) ShowDeepCleanDone(r);
            else if (offerElevate) MaybeOfferDeepClean(r);
        }
        catch (OperationCanceledException) { SetStatus("Cleaning cancelled", (Color)FindResource("cMuted")); }
        finally
        {
            Bar.Visibility = Visibility.Collapsed;
            BtnScan.IsEnabled = true;
            _busy = false;
        }
    }

    // When files are locked by running apps and we're NOT admin, offer a one-click deep clean:
    // relaunch elevated, which queues those files for deletion on the next Windows restart.
    private void MaybeOfferDeepClean(CleanResult r)
    {
        if (r.InUseFiles == 0 || CleanerService.IsAdmin()) return;

        var ans = MessageBox.Show(
            $"{Format.Size(r.InUseBytes)} is still in use by running programs, so Windows can't delete it right now.\n\n" +
            "Black Cleaner can restart as administrator and queue these files to be removed automatically " +
            "the next time you restart your PC.\n\nRun a deep clean as administrator?",
            "Black Cleaner — Deep Clean", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (ans == MessageBoxResult.Yes)
            RelaunchAsAdmin(DeepCleanArg + string.Join(",", Categories.Where(c => c.IsSelected).Select(c => c.Id)));
    }

    // Shown by the elevated deep-clean pass after it finishes.
    private void ShowDeepCleanDone(CleanResult r)
    {
        if (r.ScheduledFiles > 0)
            MessageBox.Show(
                $"Deep clean complete 🖤\n\n" +
                $"{Format.Size(r.FreedBytes)} freed now.\n" +
                $"{Format.Size(r.ScheduledBytes)} ({r.ScheduledFiles} locked files) will be removed automatically " +
                "the next time you restart Windows.\n\nRestart your PC whenever it's convenient to finish.",
                "Black Cleaner", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(
                $"Deep clean complete 🖤\n\n{Format.Size(r.FreedBytes)} freed. Nothing left in use!",
                "Black Cleaner", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ---------------- disk ----------------
    private void UpdateDisk()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
            var d = new DriveInfo(root);
            if (!d.IsReady) return;
            long total = d.TotalSize, free = d.AvailableFreeSpace, used = total - free;
            DiskBar.Value = total > 0 ? (double)used / total : 0;
            TxtDiskName.Text = "Drive " + d.Name.TrimEnd('\\');
            TxtDiskFree.Text = Format.Size(free);
            TxtDiskUsed.Text = $"{Format.Size(used)} of {Format.Size(total)} used";
        }
        catch { /* drive not ready */ }
    }

    // ---------------- helpers ----------------
    private void SetStatus(string text, Color dot)
    {
        TxtStatus.Text = text;
        Dot.Background = new SolidColorBrush(dot);
    }

    private void FlashFreed()
    {
        var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        TxtFreed.BeginAnimation(OpacityProperty, anim);
    }
}
