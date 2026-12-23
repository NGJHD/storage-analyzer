using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace StorageAnalyzer;

public sealed record DriveItem(string Path, string Letter, string Label, string Detail, double UsedPct, Brush UsedBrush)
{
    public string UsedText => UsedPct.ToString("0") + "% used";
}

public partial class MainWindow : Window
{
    const string HoverHint = "Hover a block for details  ·  click to find it in the tree  ·  double-click to zoom in  ·  right-click for actions";

    static readonly bool IsAdmin = CheckAdmin();
    static readonly Brush UsageWarn = Frozen(0xF5, 0x9E, 0x0B), UsageFull = Frozen(0xEF, 0x44, 0x44);
    static readonly Brush PillAmberBg = Frozen(0xFF, 0xF1, 0xD6), PillAmberFg = Frozen(0xB4, 0x53, 0x09);
    static readonly Brush PillGreenBg = Frozen(0xDC, 0xF5, 0xEA), PillGreenFg = Frozen(0x04, 0x78, 0x57);

    readonly RowCollection _rows = new();
    readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly Stopwatch _scanClock = new();
    readonly Storyboard _spin;

    FsNode? _root;
    Scanner? _scanner;
    CancellationTokenSource? _cts;
    string _sortKey = "Size";
    bool _sortDesc = true;
    int _sortVersion;
    bool _fromTreemap;
    TimeSpan _lastScanTime;
    DateTime _scannedAtUtc;
    bool _fromCache;        // showing a saved result rather than a scan from this session
    bool _cacheDirty;       // tree changed (delete) since it was saved
    int _deniedCount;

    public MainWindow()
    {
        InitializeComponent();
        _spin = (Storyboard)Resources["Spin"];
        Tree.ItemsSource = _rows;
        _progressTimer.Tick += (_, _) => ShowProgress();

        Treemap.NodeClicked += n => { _fromTreemap = true; try { SelectInTree(n); } finally { _fromTreemap = false; } };
        Treemap.NodeRightClicked += n => OpenMenu(BuildMenu(n), Treemap);
        Treemap.NodeHovered += n => HoverText.Text = n == null ? HoverHint
            : $"{n.FullPath}   ·   {n.SizeText}" + (n.IsDir ? $"   ·   {n.FileCount:N0} files" : "");
        Treemap.RootChanged += UpdateTreemapHeader;
        Treemap.LegendChanged += () => LegendList.ItemsSource = Treemap.Legend;

        AdminButton.Visibility = IsAdmin ? Visibility.Collapsed : Visibility.Visible;
        if (IsAdmin) Title += "  (Administrator)";
        HoverText.Text = HoverHint;
        LoadDrives();

        // "StorageAnalyzer.exe <folder>" scans that folder on launch
        // otherwise reopen the last saved scan
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        string? scanPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--theme") { i++; continue; }   // handled in App.OnStartup
            if (Directory.Exists(args[i])) scanPath = args[i];
        }
        if (scanPath != null)
            Loaded += (_, _) => _ = StartScan(scanPath);
        else if (ScanCache.Exists)
            Loaded += (_, _) => _ = LoadSavedScan();
    }

    async Task LoadSavedScan()
    {
        SetBusy(true, canStop: false);
        StatusText.Text = "Opening your last scan…";
        var snap = await Task.Run(ScanCache.TryLoad);
        SetBusy(false);
        if (snap == null) { StatusText.Text = "Ready"; return; }
        if (_root != null) return;   // a real scan won the race

        _lastScanTime = snap.Duration;
        _scannedAtUtc = snap.ScannedAtUtc;
        _deniedCount = snap.DeniedCount;
        _fromCache = true;
        LoadRoot(snap.Root);

        var driveRoot = Path.GetPathRoot(snap.Root.FullPath);
        if (DriveBox.ItemsSource is IEnumerable<DriveItem> drives &&
            drives.FirstOrDefault(d => string.Equals(d.Path, driveRoot, StringComparison.OrdinalIgnoreCase)) is { } match)
            DriveBox.SelectedItem = match;

        StatusText.Text = $"Showing your saved scan from {snap.ScannedAtUtc.ToLocalTime():d MMM yyyy, HH:mm} ({Age(snap.ScannedAtUtc)}). " +
                          "Press Scan to refresh it.";
    }

    static string Age(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} h ago";
        int days = (int)d.TotalDays;
        return days == 1 ? "yesterday" : $"{days} days ago";
    }

    // Tint the Windows 11 title bar to match the gradient header (ignored on Windows 10).
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyCaptionColor();
    }

    void ApplyCaptionColor()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var c = Themes.ToColor(Themes.Current.Caption);
        int caption = c.R | c.G << 8 | c.B << 16;   // COLORREF is 0x00BBGGRR
        int text = 0x00FFFFFF;
        DwmSetWindowAttribute(hwnd, 35 /* DWMWA_CAPTION_COLOR */, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, 36 /* DWMWA_TEXT_COLOR */, ref text, sizeof(int));
    }

    /// <summary>Delete key works wherever focus is (tree or treemap): acts on the current selection.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Delete && Tree.SelectedItem is FsNode)
        {
            DeleteNodes(SelectedNodes());
            e.Handled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _cts?.Cancel();
        // deletes changed the tree: persist it so deleted items don't reappear next launch
        if (_cacheDirty && _root != null && _cts == null)
            ScanCache.TrySave(new ScanSnapshot(_root, _scannedAtUtc, _lastScanTime, _deniedCount));
        base.OnClosing(e);
    }

    // ===================== drives & scanning =====================

    void LoadDrives()
    {
        var selected = (DriveBox.SelectedItem as DriveItem)?.Path;
        var items = new List<DriveItem>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? DriveTypeName(d.DriveType) : d.VolumeLabel;
                double pct = d.TotalSize == 0 ? 0 : 100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize;
                items.Add(new DriveItem(d.Name, d.Name.TrimEnd('\\'), label,
                    $"{Format.Bytes(d.TotalFreeSpace)} free of {Format.Bytes(d.TotalSize)}", pct,
                    pct >= 90 ? UsageFull : pct >= 75 ? UsageWarn : (Brush)FindResource("Accent")));
            }
            catch { /* drive vanished or not readable */ }
        }
        DriveBox.ItemsSource = items;
        DriveBox.SelectedItem = items.FirstOrDefault(i => i.Path == selected) ?? items.FirstOrDefault();
    }

    static string DriveTypeName(DriveType t) => t switch
    {
        DriveType.Fixed => "Local Disk",
        DriveType.Removable => "Removable",
        DriveType.Network => "Network",
        DriveType.CDRom => "Optical",
        _ => t.ToString(),
    };

    void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveBox.SelectedItem is DriveItem d) _ = StartScan(d.Path);
    }

    void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dlg.ShowDialog(this) == true) _ = StartScan(dlg.FolderName);
    }

    void CancelButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    async Task StartScan(string path)
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var scanner = _scanner = new Scanner(_cts.Token);
        SetBusy(true);
        _scanClock.Restart();
        _progressTimer.Start();
        ShowProgress();
        try
        {
            var token = _cts.Token;
            var (root, elapsed, scannedAt) = await Task.Run(() =>
            {
                var r = scanner.Scan(path);
                var el = _scanClock.Elapsed;
                var at = DateTime.UtcNow;
                // Save here, before the UI sees the tree: nothing can sort or delete while we write it.
                scanner.CurrentPath = "saving results for next time…";
                if (!token.IsCancellationRequested)
                    ScanCache.TrySave(new ScanSnapshot(r, at, el, scanner.DeniedCount));
                return (r, el, at);
            });
            _scanClock.Stop();
            _lastScanTime = elapsed;
            _scannedAtUtc = scannedAt;
            _deniedCount = scanner.DeniedCount;
            _fromCache = false;
            _cacheDirty = false;
            LoadRoot(root);
            var msg = $"Scanned {scanner.FilesScanned:N0} files ({Format.Bytes(scanner.BytesScanned)}) in {_lastScanTime.TotalSeconds:0.0}s";
            if (scanner.DeniedCount > 0)
                msg += $"   ·   {scanner.DeniedCount:N0} folder{(scanner.DeniedCount == 1 ? "" : "s")} couldn't be read" +
                       (IsAdmin ? "" : " — use Run as admin to include them");
            StatusText.Text = msg;
        }
        catch (Exception ex) when (IsCancellation(ex)) { StatusText.Text = "Scan stopped."; }
        catch (Exception ex) { StatusText.Text = "Scan failed: " + ex.Message; }
        finally
        {
            _progressTimer.Stop();
            _cts.Dispose();
            _cts = null;
            _scanner = null;
            SetBusy(false);
            LoadDrives();
        }
    }

    static bool IsCancellation(Exception ex) =>
        ex is OperationCanceledException ||
        (ex is AggregateException ae && ae.Flatten().InnerExceptions.All(i => i is OperationCanceledException));

    void SetBusy(bool on, bool canStop = true)
    {
        ScanButton.IsEnabled = BrowseButton.IsEnabled = DriveBox.IsEnabled = !on;
        CancelButton.Visibility = on && canStop ? Visibility.Visible : Visibility.Collapsed;
        Spinner.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) _spin.Begin(this, true); else _spin.Stop(this);
    }

    void ShowProgress()
    {
        if (_scanner is not { } s) return;
        StatusText.Text = $"Scanning…   {s.FilesScanned:N0} files   ·   {Format.Bytes(s.BytesScanned)}   ·   " +
                          $"{_scanClock.Elapsed:mm\\:ss}   ·   {s.CurrentPath}";
    }

    void LoadRoot(FsNode root)
    {
        _root = root;
        root.IsExpanded = true;
        _sortVersion++;
        RebuildRows();
        EmptyState.Visibility = Visibility.Collapsed;
        Treemap.Root = root;
        SelectRow(root);
        UpdateSummary();
        UpdateFileLists();
    }

    void UpdateSummary()
    {
        if (_root == null) return;
        SummaryCard.Visibility = Visibility.Visible;
        SumPath.Text = _root.FullPath;
        StatSize.Text = _root.SizeText;
        StatFiles.Text = _root.FileCount.ToString("N0");
        AgeText.Text = _fromCache ? $"Saved scan · {Age(_scannedAtUtc)}" : "Just scanned";
        AgeGlyph.Text = _fromCache ? "" : "";   // History / CheckMark
        AgePill.Background = _fromCache ? PillAmberBg : PillGreenBg;
        AgeText.Foreground = AgeGlyph.Foreground = _fromCache ? PillAmberFg : PillGreenFg;
        AgePill.ToolTip = $"Scanned {_scannedAtUtc.ToLocalTime():dddd d MMM yyyy, HH:mm}" +
                          (_fromCache ? "\nPress Scan to get up-to-date results" : "");

        StatTime.Text = _lastScanTime.TotalSeconds < 1 ? $"{_lastScanTime.TotalMilliseconds:0} ms"
                      : _lastScanTime.TotalSeconds < 60 ? $"{_lastScanTime.TotalSeconds:0.0}s"
                      : _lastScanTime.ToString(@"m\:ss");

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(_root.FullPath)!);
            long total = drive.TotalSize, free = drive.TotalFreeSpace, used = total - free;
            long scanned = Math.Min(_root.Size, used), other = Math.Max(0, used - scanned);
            SumDrive.Text = $"Drive {drive.Name.TrimEnd('\\')}  ·  {Format.Bytes(used)} used of {Format.Bytes(total)} ({Pct(used, total)})";
            StatShare.Text = Pct(_root.Size, total);
            SegScanned.Width = new GridLength(scanned, GridUnitType.Star);
            SegOther.Width = new GridLength(other, GridUnitType.Star);
            SegFree.Width = new GridLength(free, GridUnitType.Star);
            LegScanned.Text = $"Scanned  {Format.Bytes(_root.Size)}";
            LegOther.Text = $"Other used  {Format.Bytes(other)}";
            LegFree.Text = $"Free  {Format.Bytes(free)}";
        }
        catch
        {
            // network share / UNC path: no drive totals available
            SumDrive.Text = "Drive totals unavailable for this location";
            StatShare.Text = "–";
            SegScanned.Width = new GridLength(1, GridUnitType.Star);
            SegOther.Width = SegFree.Width = new GridLength(0, GridUnitType.Star);
            LegScanned.Text = $"Scanned  {_root.SizeText}";
            LegOther.Text = LegFree.Text = "";
        }
    }

    static string Pct(long a, long b) => b == 0 ? "0%" : (100.0 * a / b).ToString("0.0") + "%";

    // ===================== tree rows =====================

    void RebuildRows()
    {
        var sel = Tree.SelectedItem;
        var others = Tree.SelectedItems.OfType<FsNode>().Where(x => x != sel).ToList();
        var list = new List<FsNode>();
        if (_root != null) AddVisible(_root, list);
        _rows.ReplaceAll(list);
        if (sel != null && _rows.Contains((FsNode)sel)) SelectRow((FsNode)sel);
        foreach (var o in others)
            if (_rows.Contains(o) && !Tree.SelectedItems.Contains(o)) Tree.SelectedItems.Add(o);
    }

    void AddVisible(FsNode n, List<FsNode> list)
    {
        list.Add(n);
        if (!n.IsExpanded || !n.HasChildren) return;
        EnsureSorted(n);
        foreach (var c in n.Children!) AddVisible(c, list);
    }

    void EnsureSorted(FsNode n)
    {
        if (n.SortVersion == _sortVersion || n.Children == null) return;
        n.Children.Sort(Compare);
        n.SortVersion = _sortVersion;
    }

    int Compare(FsNode a, FsNode b)
    {
        if (_sortDesc) (a, b) = (b, a);
        int r = _sortKey switch
        {
            "Name" => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
            "FileCount" => a.FileCount.CompareTo(b.FileCount),
            "LastModified" => a.LastModified.CompareTo(b.LastModified),
            _ => a.Size.CompareTo(b.Size),
        };
        return r != 0 ? r : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
    }

    void Expand(FsNode n)
    {
        if (n.IsExpanded || !n.HasChildren) return;
        n.IsExpanded = true;
        int idx = _rows.IndexOf(n);
        if (idx < 0) return;
        var sel = Tree.SelectedItem as FsNode;
        EnsureSorted(n);
        var list = new List<FsNode>();
        foreach (var c in n.Children!) AddVisible(c, list);
        _rows.InsertRange(idx + 1, list);
        if (sel != null && Tree.SelectedItem != sel) Tree.SelectedItem = sel;
    }

    void Collapse(FsNode n)
    {
        if (!n.IsExpanded) return;
        n.IsExpanded = false;
        int idx = _rows.IndexOf(n);
        if (idx < 0) return;
        var sel = Tree.SelectedItem as FsNode;
        int end = idx + 1;
        while (end < _rows.Count && _rows[end].Depth > n.Depth) end++;
        _rows.RemoveRange(idx + 1, end - idx - 1);
        if (sel != null && sel != n && IsUnder(sel, n)) SelectRow(n);
        else if (sel != null && Tree.SelectedItem != sel) Tree.SelectedItem = sel;
    }

    void Toggle(FsNode n)
    {
        if (n.IsExpanded) Collapse(n); else Expand(n);
    }

    static bool IsUnder(FsNode n, FsNode ancestor)
    {
        for (var a = n; a != null; a = a.Parent) if (a == ancestor) return true;
        return false;
    }

    void SelectRow(FsNode n)
    {
        Tree.SelectedItem = n;
        Tree.ScrollIntoView(n);
        Tree.CurrentCell = new DataGridCellInfo(n, Tree.Columns[0]);
    }

    void SelectInTree(FsNode n)
    {
        var chain = new List<FsNode>();
        for (var a = n.Parent; a != null; a = a.Parent) chain.Add(a);
        for (int i = chain.Count - 1; i >= 0; i--) Expand(chain[i]);
        SelectRow(n);
    }

    // ===================== tree events =====================

    void Expander_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FsNode n) Toggle(n);
        e.Handled = true;
    }

    void Row_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInside<ButtonBase>(e.OriginalSource as DependencyObject)) return;
        if ((sender as DataGridRow)?.Item is FsNode { IsDir: true } n) { Toggle(n); e.Handled = true; }
    }

    void Row_RightDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as DataGridRow)?.Item is not FsNode n) return;
        // right-clicking inside a multi-selection keeps it; elsewhere it selects just that row
        if (!Tree.SelectedItems.Contains(n)) SelectRow(n);
        OpenMenu(BuildMenu(n), Tree);
        e.Handled = true;
    }

    void Tree_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var key = e.Column.SortMemberPath;
        _sortDesc = key == _sortKey ? !_sortDesc : key != "Name";
        _sortKey = key;
        foreach (var c in Tree.Columns) c.SortDirection = null;
        e.Column.SortDirection = _sortDesc ? ListSortDirection.Descending : ListSortDirection.Ascending;
        _sortVersion++;
        RebuildRows();
    }

    void Tree_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var n = Tree.SelectedItem as FsNode;
        Treemap.Selected = n;
        if (n != null && !_fromTreemap && Treemap.Root != null && !IsUnder(n, Treemap.Root))
            Treemap.Root = _root;
    }

    void Tree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Tree.SelectedItem is not FsNode n) return;
        switch (e.Key)
        {
            case Key.Right:
                if (n.HasChildren && !n.IsExpanded) Expand(n);
                else if (n.IsExpanded) { int i = _rows.IndexOf(n); if (i + 1 < _rows.Count) SelectRow(_rows[i + 1]); }
                e.Handled = true;
                break;
            case Key.Left:
                if (n.IsExpanded) Collapse(n);
                else if (n.Parent != null) SelectRow(n.Parent);
                e.Handled = true;
                break;
            case Key.Enter:
                Toggle(n);
                e.Handled = true;
                break;
            case Key.Apps:
                OpenMenu(BuildMenu(n), Tree);
                e.Handled = true;
                break;
        }
    }

    static bool IsInside<T>(DependencyObject? d) where T : DependencyObject
    {
        for (; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T) return true;
        return false;
    }

    // ===================== treemap =====================

    void UpdateTreemapHeader()
    {
        var r = Treemap.Root;
        TreemapTitle.Text = r == null ? "" : $"{r.FullPath}  ·  {r.SizeText}";
        UpButton.IsEnabled = r?.Parent != null;
    }

    void UpButton_Click(object sender, RoutedEventArgs e)
    {
        if (Treemap.Root?.Parent is { } p) Treemap.Root = p;
    }

    // ===================== file lists (recent big / biggest) =====================

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (TreemapPanel == null) return;   // fires during InitializeComponent
        TreemapPanel.Visibility = TabTreemap.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        RecentPanel.Visibility = TabRecent.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        BiggestPanel.Visibility = TabBiggest.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    void UpdateFileLists()
    {
        if (_root == null) return;
        var (recent, biggest) = FileRanker.Compute(_root);

        SetFileItems(RecentList, recent);
        RecentEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentList.Visibility = recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentSub.Text = recent.Count == 0 ? "" :
            $"{recent.Count} file{(recent.Count == 1 ? "" : "s")} over 1 GB created since " +
            $"{DateTime.Now.AddDays(-FileRanker.RecentDays):d MMM}  ·  {Format.Bytes(recent.Sum(f => f.Node.Size))} in total" +
            (recent.Count == FileRanker.RecentCount ? $"  ·  showing the largest {FileRanker.RecentCount}" : "");
        RecentCountText.Text = recent.Count.ToString();
        RecentCountPill.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        SetFileItems(BiggestList, biggest);
        BiggestEmpty.Visibility = biggest.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BiggestList.Visibility = biggest.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        BiggestSub.Text = biggest.Count == 0 ? "" :
            $"The {biggest.Count} largest files in {_root.FullPath}  ·  {Format.Bytes(biggest.Sum(f => f.Node.Size))} together" +
            (_root.Size > 0 ? $" ({Pct(biggest.Sum(f => f.Node.Size), _root.Size)} of the scan)" : "");
    }

    /// <summary>Replace a list's rows, keeping the column the user sorted by.</summary>
    static void SetFileItems(DataGrid grid, List<FileEntry> items)
    {
        // Read the sort first: setting ItemsSource clears both the sort and the header arrows.
        var col = grid.Columns.FirstOrDefault(c => c.SortDirection != null);
        var dir = col?.SortDirection;
        grid.ItemsSource = items;
        if (col == null || dir == null) return;
        grid.Items.SortDescriptions.Clear();
        grid.Items.SortDescriptions.Add(new SortDescription(col.SortMemberPath, dir.Value));
        col.SortDirection = dir;
    }

    /// <summary>Size and date sort largest/newest first on the first click; name and rank A→Z / 1→N.</summary>
    void FileList_Sorting(object sender, DataGridSortingEventArgs e)
    {
        var key = e.Column.SortMemberPath;
        bool descFirst = key is "Node.Size" or "When";
        // DataGrid flips Ascending → Descending and anything else → Ascending
        if (e.Column.SortDirection == null && descFirst) e.Column.SortDirection = ListSortDirection.Ascending;
    }

    /// <summary>Selecting a file in a list selects it in the tree too, so Delete and the menu act on it.</summary>
    void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if ((sender as DataGrid)?.SelectedItem is FileEntry f && f.Node.Parent != null) SelectInTree(f.Node);
    }

    void FileRow_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as DataGridRow)?.Item is FileEntry f) { ShellOpen(f.Node.FullPath); e.Handled = true; }
    }

    void FileRow_RightDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow { Item: FileEntry f } row) return;
        row.IsSelected = true;
        SelectInTree(f.Node);
        OpenMenu(BuildMenu(f.Node), row);
        e.Handled = true;
    }

    // ===================== actions =====================

    ContextMenu BuildMenu(FsNode n)
    {
        var m = new ContextMenu();
        var path = n.FullPath;

        void Add(string glyph, string header, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, Tag = glyph, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            m.Items.Add(mi);
        }

        Add("", n.IsDir ? "Open folder" : "Open", () => ShellOpen(path));
        Add("", "Show in Explorer", () => ShowInExplorer(n));
        Add("", "Copy path", () => { try { Clipboard.SetText(path); StatusText.Text = "Copied: " + path; } catch { } });
        if (n.IsDir && n.HasChildren && n != Treemap.Root)
        {
            m.Items.Add(new Separator());
            Add("", "Zoom treemap here", () => Treemap.Root = n);
        }
        m.Items.Add(new Separator());
        var targets = Tree.SelectedItems.Contains(n) ? SelectedNodes() : new List<FsNode> { n };
        if (targets.Count == 0) targets.Add(n);
        var del = new MenuItem
        {
            Header = targets.Count > 1 ? $"Move {targets.Count:N0} items to Recycle Bin…" : "Move to Recycle Bin…",
            Tag ="",
            Foreground = UsageFull, IsEnabled = targets.All(t => t.Parent != null) && _cts == null,
        };
        del.Click += (_, _) => DeleteNodes(targets);
        m.Items.Add(del);
        return m;
    }

    static void OpenMenu(ContextMenu m, UIElement target)
    {
        m.PlacementTarget = target;
        m.Placement = PlacementMode.MousePoint;
        m.IsOpen = true;
    }

    void ShellOpen(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = "Couldn't open: " + ex.Message; }
    }

    void ShowInExplorer(FsNode n)
    {
        if (n.Parent == null) { ShellOpen(n.FullPath); return; }
        try { Process.Start("explorer.exe", $"/select,\"{n.FullPath}\""); }
        catch (Exception ex) { StatusText.Text = "Couldn't open Explorer: " + ex.Message; }
    }

    /// <summary>Selected rows that can be deleted: no root, and nothing whose ancestor is also selected.</summary>
    List<FsNode> SelectedNodes()
    {
        var sel = Tree.SelectedItems.OfType<FsNode>().Where(x => x.Parent != null).ToHashSet();
        return sel.Where(x => { for (var a = x.Parent; a != null; a = a.Parent) if (sel.Contains(a)) return false; return true; })
                  .OrderBy(x => _rows.IndexOf(x)).ToList();
    }

    void DeleteNodes(List<FsNode> nodes)
    {
        nodes = nodes.Where(x => x.Parent != null).ToList();
        if (nodes.Count == 0 || _cts != null) return;

        string prompt;
        if (nodes.Count == 1)
        {
            var n = nodes[0];
            var kind = n.IsDir ? $"folder ({n.FileCount:N0} files)" : "file";
            prompt = $"Move this {kind} to the Recycle Bin?\n\n{n.FullPath}\n{n.SizeText}";
        }
        else
        {
            long total = nodes.Sum(x => x.Size);
            const int shown = 8;
            var lines = string.Join("\n", nodes.Take(shown).Select(x => $"{x.FullPath}  ({x.SizeText})"));
            if (nodes.Count > shown) lines += $"\n…and {nodes.Count - shown:N0} more";
            prompt = $"Move these {nodes.Count:N0} items ({Format.Bytes(total)}) to the Recycle Bin?\n\n{lines}";
        }
        if (MessageBox.Show(this, prompt, "Move to Recycle Bin", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;

        var vbUi = Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs;
        var bin = Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin;
        var done = new List<FsNode>();
        var failed = new List<string>();
        foreach (var n in nodes)
        {
            try
            {
                if (n.IsDir) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(n.FullPath, vbUi, bin);
                else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(n.FullPath, vbUi, bin);
                done.Add(n);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { failed.Add($"{n.FullPath}\n   {ex.Message}"); }
        }

        if (done.Count > 0)
        {
            foreach (var n in done) RemoveNode(n, finish: false);
            FinishRemove(done[^1].Parent!);
            _cacheDirty = true;
            StatusText.Text = done.Count == 1
                ? $"Moved to Recycle Bin: {done[0].FullPath} ({done[0].SizeText})"
                : $"Moved {done.Count:N0} items to Recycle Bin ({Format.Bytes(done.Sum(x => x.Size))})";
        }
        if (failed.Count > 0)
            MessageBox.Show(this, string.Join("\n\n", failed.Take(10)) + (failed.Count > 10 ? $"\n\n…and {failed.Count - 10} more" : ""),
                "Couldn't delete", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    void RemoveNode(FsNode n, bool finish = true)
    {
        var parent = n.Parent!;
        int idx = _rows.IndexOf(n);
        if (idx >= 0)
        {
            int end = idx + 1;
            while (end < _rows.Count && _rows[end].Depth > n.Depth) end++;
            _rows.RemoveRange(idx, end - idx);
        }
        parent.Children!.Remove(n);
        for (var a = parent; a != null; a = a.Parent)
        {
            a.Size -= n.Size;
            a.FileCount -= n.FileCount;
        }
        if (Treemap.Root != null && IsUnder(Treemap.Root, n)) Treemap.Root = parent;
        if (finish) FinishRemove(parent);
    }

    /// <summary>Refresh everything that shows sizes once one or more nodes have been removed.</summary>
    void FinishRemove(FsNode selectAfter)
    {
        // Parent folders shrank, so they may no longer be in order.
        if (_sortKey is "Size" or "FileCount")
        {
            _sortVersion++;
            RebuildRows();
        }
        foreach (var r in _rows) r.Refresh();
        Treemap.Refresh();
        UpdateTreemapHeader();
        SelectRow(selectAfter);
        LoadDrives();
        UpdateSummary();
        UpdateFileLists();
    }

    void AdminButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (Win32Exception) { /* user declined the UAC prompt */ }
    }

    static bool CheckAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }
}
