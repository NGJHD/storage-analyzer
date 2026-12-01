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
    static readonly Brush UsageOk = Frozen(0x63, 0x66, 0xF1), UsageWarn = Frozen(0xF5, 0x9E, 0x0B), UsageFull = Frozen(0xEF, 0x44, 0x44);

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
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && Directory.Exists(args[1]))
            Loaded += (_, _) => _ = StartScan(args[1]);
    }

    /// <summary>Delete key works wherever focus is (tree or treemap): acts on the current selection.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Delete && Tree.SelectedItem is FsNode n)
        {
            DeleteNode(n);
            e.Handled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _cts?.Cancel();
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
                    pct >= 90 ? UsageFull : pct >= 75 ? UsageWarn : UsageOk));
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
        SetScanning(true);
        _scanClock.Restart();
        _progressTimer.Start();
        ShowProgress();
        try
        {
            var root = await Task.Run(() => scanner.Scan(path));
            _scanClock.Stop();
            _lastScanTime = _scanClock.Elapsed;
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
            SetScanning(false);
            LoadDrives();
        }
    }

    static bool IsCancellation(Exception ex) =>
        ex is OperationCanceledException ||
        (ex is AggregateException ae && ae.Flatten().InnerExceptions.All(i => i is OperationCanceledException));

    void SetScanning(bool on)
    {
        ScanButton.IsEnabled = BrowseButton.IsEnabled = DriveBox.IsEnabled = !on;
        CancelButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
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
    }

    void UpdateSummary()
    {
        if (_root == null) return;
        SummaryCard.Visibility = Visibility.Visible;
        SumPath.Text = _root.FullPath;
        StatSize.Text = _root.SizeText;
        StatFiles.Text = _root.FileCount.ToString("N0");
        StatTime.Text = _lastScanTime.TotalSeconds < 60 ? $"{_lastScanTime.TotalSeconds:0.0}s" : _lastScanTime.ToString(@"m\:ss");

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
        var list = new List<FsNode>();
        if (_root != null) AddVisible(_root, list);
        _rows.ReplaceAll(list);
        if (sel != null && _rows.Contains((FsNode)sel)) SelectRow((FsNode)sel);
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
        SelectRow(n);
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
        var del = new MenuItem
        {
            Header = "Move to Recycle Bin…", Tag = "",
            Foreground = UsageFull, IsEnabled = n.Parent != null && _cts == null,
        };
        del.Click += (_, _) => DeleteNode(n);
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

    void DeleteNode(FsNode n)
    {
        if (n.Parent == null || _cts != null) return;
        var path = n.FullPath;
        var kind = n.IsDir ? $"folder ({n.FileCount:N0} files)" : "file";
        if (MessageBox.Show(this, $"Move this {kind} to the Recycle Bin?\n\n{path}\n{n.SizeText}",
                "Move to Recycle Bin", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        try
        {
            var vbUi = Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs;
            var bin = Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin;
            if (n.IsDir) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, vbUi, bin);
            else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, vbUi, bin);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Couldn't delete", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        RemoveNode(n);
        StatusText.Text = $"Moved to Recycle Bin: {path} ({n.SizeText})";
    }

    void RemoveNode(FsNode n)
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
        foreach (var r in _rows) r.Refresh();

        if (Treemap.Root != null && IsUnder(Treemap.Root, n)) Treemap.Root = parent;
        else { Treemap.Refresh(); UpdateTreemapHeader(); }
        SelectRow(parent);
        LoadDrives();
        UpdateSummary();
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
