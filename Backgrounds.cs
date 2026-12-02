using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StorageAnalyzer;

public enum PageStyle { Plain, Paper, Midnight }

/// <summary>
/// The page background behind the cards, as three stacked layers (base, glow, grid), so the dark style can
/// combine stretched glows with a fixed-size tiled grid. Unused layers are transparent.
/// </summary>
public static class Backgrounds
{
    public static (Brush Base, Brush Glow, Brush Grid) Build(Theme t, PageStyle style) => style switch
    {
        PageStyle.Paper => (Paper(Themes.ToColor(t.AppBg)), Brushes.Transparent, Brushes.Transparent),
        PageStyle.Midnight => (MidnightBase(), Glows(t), GridLines()),
        _ => (Themes.Brush(t.AppBg), Brushes.Transparent, Brushes.Transparent),
    };

    // ---------------- Paper ----------------

    /// <summary>Seamless 256 px paper tile: soft mottling (tileable value noise) + fine grain + a few fibres/specks.</summary>
    static Brush Paper(Color baseColor)
    {
        const int N = 256;
        var rnd = new Random(7);
        var coarse = Layer(rnd, 4);
        var mid = Layer(rnd, 12);
        var px = new int[N * N];

        // warm the theme background toward paper
        double br = baseColor.R + 7, bg = baseColor.G + 4, bb = baseColor.B - 4;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                double v = (Sample(coarse, 4, x, y, N) - 0.5) * 22    // large soft blotches
                         + (Sample(mid, 12, x, y, N) - 0.5) * 14      // medium mottling
                         + (rnd.NextDouble() - 0.5) * 16;              // fine grain
                if (rnd.NextDouble() < 0.004) v -= 18;                 // specks
                px[y * N + x] = Pack(br + v, bg + v, bb + v * 1.1);
            }

        // fibres: short, slightly darker curved strokes
        for (int f = 0; f < 160; f++)
        {
            double x = rnd.Next(N), y = rnd.Next(N), a = rnd.NextDouble() * Math.PI, bend = (rnd.NextDouble() - 0.5) * 0.15;
            int len = 8 + rnd.Next(26);
            double dark = 8 + rnd.Next(8);
            for (int i = 0; i < len; i++, a += bend)
            {
                x += Math.Cos(a); y += Math.Sin(a);
                int ix = (((int)x) % N + N) % N, iy = (((int)y) % N + N) % N;
                int c = px[iy * N + ix];
                px[iy * N + ix] = Pack(((c >> 16) & 0xFF) - dark, ((c >> 8) & 0xFF) - dark, (c & 0xFF) - dark * 0.8);
            }
        }

        var bmp = new WriteableBitmap(N, N, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, N, N), px, N * 4, 0);
        bmp.Freeze();
        var brush = new ImageBrush(bmp)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, N, N),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
        };
        brush.Freeze();
        return brush;
    }

    static double[] Layer(Random rnd, int cells)
    {
        var g = new double[cells * cells];
        for (int i = 0; i < g.Length; i++) g[i] = rnd.NextDouble();
        return g;
    }

    /// <summary>Smooth value noise that wraps at the tile edge, so the tile is seamless.</summary>
    static double Sample(double[] g, int cells, double x, double y, int n)
    {
        double fx = x * cells / n, fy = y * cells / n;
        int x0 = (int)fx, y0 = (int)fy, x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
        double tx = fx - x0, ty = fy - y0;
        tx = tx * tx * (3 - 2 * tx);
        ty = ty * ty * (3 - 2 * ty);
        double a = g[y0 * cells + x0] + (g[y0 * cells + x1] - g[y0 * cells + x0]) * tx;
        double b = g[y1 * cells + x0] + (g[y1 * cells + x1] - g[y1 * cells + x0]) * tx;
        return a + (b - a) * ty;
    }

    static int Pack(double r, double g, double b) => unchecked((int)(0xFF000000u
        | (uint)Math.Clamp((int)r, 0, 255) << 16 | (uint)Math.Clamp((int)g, 0, 255) << 8 | (uint)Math.Clamp((int)b, 0, 255)));

    // ---------------- Midnight ----------------

    static Brush MidnightBase()
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.4, 1) };
        g.GradientStops.Add(new GradientStop(Themes.ToColor("#0A1020"), 0));
        g.GradientStops.Add(new GradientStop(Themes.ToColor("#111A2E"), 0.55));
        g.GradientStops.Add(new GradientStop(Themes.ToColor("#0B1222"), 1));
        g.Freeze();
        return g;
    }

    /// <summary>Two soft translucent glows in the theme's accent colours (top-left and bottom-right).</summary>
    static Brush Glows(Theme t)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, 1))));
        group.Children.Add(Glow(Themes.ToColor(t.Accent), 0.14, 0.05, 0.62, 0.75, 110));
        group.Children.Add(Glow(Themes.ToColor(t.Accent2), 0.92, 0.98, 0.55, 0.65, 80));
        var b = new DrawingBrush(group) { Stretch = Stretch.Fill };
        b.Freeze();
        return b;
    }

    static GeometryDrawing Glow(Color c, double cx, double cy, double rx, double ry, byte alpha)
    {
        var g = new RadialGradientBrush
        {
            Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy),
            RadiusX = rx, RadiusY = ry, MappingMode = BrushMappingMode.Absolute,
        };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 0));
        g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha / 3), c.R, c.G, c.B), 0.45));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
        return new GeometryDrawing(g, null, new RectangleGeometry(new Rect(0, 0, 1, 1)));
    }

    /// <summary>Faint tech grid: 1 px lines every 44 px (the window fades it out toward the bottom).</summary>
    static Brush GridLines()
    {
        const double cell = 44;
        var line = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
        line.Freeze();
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, cell, cell))));
        group.Children.Add(new GeometryDrawing(line, null, new RectangleGeometry(new Rect(0, 0, cell, 1))));
        group.Children.Add(new GeometryDrawing(line, null, new RectangleGeometry(new Rect(0, 0, 1, cell))));
        var b = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, cell, cell),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
        };
        RenderOptions.SetCachingHint(b, CachingHint.Cache);
        b.Freeze();
        return b;
    }
}
