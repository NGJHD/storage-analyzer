using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StorageAnalyzer;

public sealed record LegendItem(string Label, Brush Swatch, string SizeText);

/// <summary>
/// Squarified, cushion-shaded treemap (van Wijk shading, as in WinDirStat), rasterised into a WriteableBitmap.
/// Files are coloured by extension (top 9 by size get palette colours).
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    const double Height0 = 0.30, ScaleF = 0.88, Ambient = 0.42, Bright = 1.08;
    const int MinSplitPx = 4;                         // don't subdivide folders smaller than this
    static readonly double Lx, Ly, Lz;                 // light direction (top-left)

    /// <summary>File-type colours, biggest type first. Set by <see cref="Themes.Apply"/>.</summary>
    public static uint[] Palette { get; set; } =
    [
        0x3B82F6, 0xF59E0B, 0x10B981, 0xEF4444, 0x06B6D4,
        0xEC4899, 0x84CC16, 0xF97316, 0x14B8A6,
    ];
    const uint OtherColor = 0xA8B1C2, DirColor = 0x8B95A7, BackColor = 0xF1F5F9;

    static readonly Pen OuterPen = MakePen(Color.FromArgb(200, 15, 23, 42), 3.5);
    static readonly Pen InnerPen = MakePen(Colors.White, 1.5);
    static readonly Brush BackBrush = MakeBrush(BackColor);

    readonly Dictionary<FsNode, Rect> _rects = new();
    readonly Dictionary<string, uint> _extColors = new(StringComparer.OrdinalIgnoreCase);
    readonly DispatcherTimer _resizeTimer;
    WriteableBitmap? _bmp;
    int[]? _px;
    int _w, _h;
    bool _dirty = true, _colorsDirty = true;
    FsNode? _root, _selected, _lastHover;

    static TreemapControl()
    {
        double len = Math.Sqrt(1 + 1 + 100);
        Lx = -1 / len; Ly = -1 / len; Lz = 10 / len;
    }

    public TreemapControl()
    {
        _resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _resizeTimer.Tick += (_, _) => { _resizeTimer.Stop(); _dirty = true; InvalidateVisual(); };
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public event Action<FsNode>? NodeClicked;
    public event Action<FsNode>? NodeRightClicked;
    public event Action<FsNode?>? NodeHovered;
    public event Action? RootChanged;
    public event Action? LegendChanged;

    public IReadOnlyList<LegendItem> Legend { get; private set; } = [];

    public FsNode? Root
    {
        get => _root;
        set { _root = value; Refresh(); RootChanged?.Invoke(); }
    }

    public FsNode? Selected
    {
        get => _selected;
        set { _selected = value; InvalidateVisual(); }
    }

    /// <summary>Re-layout after the tree changed (e.g. a delete).</summary>
    public void Refresh() { _colorsDirty = true; _dirty = true; InvalidateVisual(); }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_bmp == null) _dirty = true;            // first layout: draw immediately
        else { _resizeTimer.Stop(); _resizeTimer.Start(); }   // while resizing: stretch old bitmap
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { _dirty = true; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(RenderSize);
        dc.DrawRectangle(BackBrush, null, bounds);
        if (_dirty && !_resizeTimer.IsEnabled) { Rebuild(); _dirty = false; }
        if (_bmp == null) return;
        dc.DrawImage(_bmp, bounds);

        // highlight the selection (or its nearest visible ancestor)
        var hl = _selected;
        Rect r = default;
        while (hl != null && !_rects.TryGetValue(hl, out r)) hl = hl.Parent;
        if (hl == null || hl == _root) return;
        double kx = ActualWidth / _w, ky = ActualHeight / _h;
        var rr = new Rect(r.X * kx, r.Y * ky, r.Width * kx, r.Height * ky);
        if (rr.Width > 4 && rr.Height > 4) rr.Inflate(-1, -1);
        dc.DrawRectangle(null, OuterPen, rr);
        dc.DrawRectangle(null, InnerPen, rr);
    }

    // ---------------- layout + raster ----------------

    void Rebuild()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _w = Math.Max(0, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        _h = Math.Max(0, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
        _rects.Clear();
        if (_colorsDirty) { ComputeColors(); _colorsDirty = false; }
        if (_w < 1 || _h < 1 || _root == null) { _bmp = null; return; }

        _px = new int[_w * _h];
        Array.Fill(_px, unchecked((int)(0xFF000000u | BackColor)));
        if (_root.Size > 0) Layout(_root, new Rect(0, 0, _w, _h), new double[4], Height0);

        _bmp = new WriteableBitmap(_w, _h, 96, 96, PixelFormats.Bgra32, null);
        _bmp.WritePixels(new Int32Rect(0, 0, _w, _h), _px, _w * 4, 0);
        _px = null;
    }

    void Layout(FsNode n, Rect r, double[] parentSurface, double h)
    {
        var s = (double[])parentSurface.Clone();
        AddRidge(r, s, h);
        _rects[n] = r;

        if (n.IsDir && n.Children != null && r.Width >= MinSplitPx && r.Height >= MinSplitPx)
        {
            var kids = n.Children.Where(c => c.Size > 0).ToArray();
            if (kids.Length > 0)
            {
                Array.Sort(kids, (a, b) => b.Size.CompareTo(a.Size));
                Squarify(kids, r, s, h * ScaleF);
                return;
            }
        }
        Paint(r, s, ColorFor(n));
    }

    void Squarify(FsNode[] kids, Rect r, double[] surface, double h)
    {
        double total = 0;
        foreach (var k in kids) total += k.Size;
        double x = r.X, y = r.Y, w = r.Width, hh = r.Height;
        double scale = w * hh / total;
        int i = 0, n = kids.Length;

        while (i < n)
        {
            double side = Math.Min(w, hh);
            if (side <= 0) break;
            double maxA = kids[i].Size * scale, rowSum = 0, best = double.MaxValue;
            int j = i;
            while (j < n)
            {
                double a = kids[j].Size * scale, s2 = rowSum + a;
                double ratio = Math.Max(side * side * maxA / (s2 * s2), s2 * s2 / (side * side * a));
                if (j > i && ratio > best) break;
                best = ratio; rowSum = s2; j++;
            }

            bool vertical = w >= hh;                      // strip along the left edge, items stacked down
            double thick = j == n ? (vertical ? w : hh) : rowSum / side;
            double pos = vertical ? y : x, end = vertical ? y + hh : x + w;
            for (int k = i; k < j; k++)
            {
                double len = k == j - 1 ? end - pos : kids[k].Size * scale / thick;
                len = Math.Max(0, len);
                var cr = vertical ? new Rect(x, pos, Math.Max(0, thick), len)
                                  : new Rect(pos, y, len, Math.Max(0, thick));
                pos += len;
                Layout(kids[k], cr, surface, h);
            }
            if (vertical) { x += thick; w -= thick; } else { y += thick; hh -= thick; }
            i = j;
        }
    }

    static void AddRidge(Rect r, double[] s, double h)
    {
        if (r.Width > 0) { double h4 = 4 * h / r.Width; s[0] += h4 * (r.Right + r.Left); s[2] -= h4; }
        if (r.Height > 0) { double h4 = 4 * h / r.Height; s[1] += h4 * (r.Bottom + r.Top); s[3] -= h4; }
    }

    void Paint(Rect r, double[] s, uint rgb)
    {
        int x0 = Math.Clamp((int)Math.Round(r.Left), 0, _w), x1 = Math.Clamp((int)Math.Round(r.Right), 0, _w);
        int y0 = Math.Clamp((int)Math.Round(r.Top), 0, _h), y1 = Math.Clamp((int)Math.Round(r.Bottom), 0, _h);
        double cr = (rgb >> 16) & 0xFF, cg = (rgb >> 8) & 0xFF, cb = rgb & 0xFF;
        var px = _px!;
        for (int iy = y0; iy < y1; iy++)
        {
            double ny = -(2 * s[3] * (iy + 0.5) + s[1]);
            int row = iy * _w;
            for (int ix = x0; ix < x1; ix++)
            {
                double nx = -(2 * s[2] * (ix + 0.5) + s[0]);
                double cosa = (nx * Lx + ny * Ly + Lz) / Math.Sqrt(nx * nx + ny * ny + 1);
                if (cosa > 1) cosa = 1;
                double p = (1 - Ambient) * cosa;
                if (p < 0) p = 0;
                p = (p + Ambient) * Bright;
                uint R = (uint)Math.Min(255, cr * p), G = (uint)Math.Min(255, cg * p), B = (uint)Math.Min(255, cb * p);
                px[row + ix] = unchecked((int)(0xFF000000u | R << 16 | G << 8 | B));
            }
        }
    }

    // ---------------- colours ----------------

    static string Ext(FsNode n)
    {
        int i = n.Name.LastIndexOf('.');
        return i > 0 ? n.Name[i..].ToLowerInvariant() : "";
    }

    uint ColorFor(FsNode n) =>
        n.IsDir ? DirColor : _extColors.TryGetValue(Ext(n), out var c) ? c : OtherColor;

    void ComputeColors()
    {
        _extColors.Clear();
        var legend = new List<LegendItem>();
        if (_root != null)
        {
            var totals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<FsNode>();
            stack.Push(_root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n.Children != null) { foreach (var c in n.Children) stack.Push(c); }
                else if (n.Size > 0)
                {
                    var e = Ext(n);
                    totals[e] = totals.GetValueOrDefault(e) + n.Size;
                }
            }
            long shown = 0;
            var palette = Palette;
            foreach (var (ext, size) in totals.OrderByDescending(kv => kv.Value).Take(palette.Length))
            {
                var color = palette[_extColors.Count];
                _extColors[ext] = color;
                legend.Add(new LegendItem(ext == "" ? "(no ext)" : ext, MakeBrush(color), Format.Bytes(size)));
                shown += size;
            }
            long other = totals.Values.Sum() - shown;
            if (other > 0) legend.Add(new LegendItem("other", MakeBrush(OtherColor), Format.Bytes(other)));
        }
        Legend = legend;
        LegendChanged?.Invoke();
    }

    // ---------------- mouse ----------------

    FsNode? HitTest(Point p, bool topLevelOnly = false)
    {
        if (_root == null || _w == 0 || ActualWidth <= 0 || ActualHeight <= 0) return null;
        double x = p.X * _w / ActualWidth, y = p.Y * _h / ActualHeight;
        if (!_rects.TryGetValue(_root, out var rr) || !rr.Contains(x, y)) return null;
        var n = _root;
        while (n.Children != null)
        {
            FsNode? next = null;
            foreach (var c in n.Children)
                if (_rects.TryGetValue(c, out var cr) && cr.Width > 0 && cr.Height > 0 && cr.Contains(x, y)) { next = c; break; }
            if (next == null) break;
            n = next;
            if (topLevelOnly) break;
        }
        return n;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var n = HitTest(e.GetPosition(this));
        if (n == _lastHover) return;
        _lastHover = n;
        NodeHovered?.Invoke(n);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _lastHover = null;
        NodeHovered?.Invoke(null);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (e.ClickCount == 2)
        {
            var z = HitTest(p, topLevelOnly: true);
            if (z is { IsDir: true, HasChildren: true } && z != _root) Root = z;
        }
        else if (HitTest(p) is { } n) NodeClicked?.Invoke(n);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (HitTest(e.GetPosition(this)) is not { } n) return;
        NodeClicked?.Invoke(n);
        NodeRightClicked?.Invoke(n);
        e.Handled = true;
    }

    static SolidColorBrush MakeBrush(uint rgb)
    {
        var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        b.Freeze();
        return b;
    }

    static Pen MakePen(Color c, double t)
    {
        var p = new Pen(new SolidColorBrush(c), t);
        p.Freeze();
        return p;
    }
}
