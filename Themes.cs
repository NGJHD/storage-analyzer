using System.Windows;
using System.Windows.Media;

namespace StorageAnalyzer;

/// <summary>A colour theme. Every themed colour in the UI comes from here (XAML uses DynamicResource keys).</summary>
public sealed record Theme(
    string Name,
    string GradA, string GradB,                         // header / brand gradient
    string Accent, string AccentHover, string AccentPressed,
    string AccentSoft, string AccentInk,                // tinted background / dark text on it
    string HeaderSub,                                   // subtitle text on the header
    string AppBg, string Tint, string Line, string Track,
    string RowAlt, string RowHover, string RowSelected,
    string Accent2, string Accent2Soft, string Accent2Ink,   // second stat tile
    string OtherUsed,                                   // "other used" segment of the drive bar
    string[] Bars,                                      // % bars, cycling by tree depth
    uint[] Treemap,                                     // file-type colours, biggest type first
    string Caption);                                    // Windows title bar: must differ from GradA or they merge

public static class Themes
{
    public static readonly Theme[] All =
    [
        new("Graphite", "#475569", "#64748B",
            "#0284C7", "#0369A1", "#075985", "#E0F0FB", "#075985", "#E2E8F0",
            "#E4E7EC", "#F2F4F7", "#D5DAE1", "#E3E7EC",
            "#F8F9FB", "#EEF1F5", "#DCEBF7",
            "#0D9488", "#DDF3F1", "#115E59", "#BAC2CE",
            ["#0284C7", "#0D9488", "#F59E0B", "#64748B", "#10B981", "#E11D48"],
            [0x0EA5E9, 0xF59E0B, 0x10B981, 0xEF4444, 0x8B5CF6, 0xEC4899, 0x84CC16, 0xF97316, 0x14B8A6],
            "#334155"),

        new("Ocean", "#1D4ED8", "#0891B2",
            "#2563EB", "#1D4ED8", "#1E40AF", "#E4EDFD", "#1E3A8A", "#CFE3FA",
            "#E2E8F1", "#F0F4FA", "#D3DCE8", "#E3E9F2",
            "#F6F9FD", "#EAF1FB", "#D8E6FC",
            "#0891B2", "#E0F4F8", "#0E7490", "#B4C2D8",
            ["#2563EB", "#0891B2", "#0EA5E9", "#14B8A6", "#F59E0B", "#64748B"],
            [0x3B82F6, 0xF59E0B, 0x10B981, 0xEF4444, 0x06B6D4, 0xEC4899, 0x84CC16, 0xF97316, 0x14B8A6],
            "#1E3A8A"),

        new("Emerald", "#047857", "#0D9488",
            "#059669", "#047857", "#065F46", "#DDF4EA", "#065F46", "#C9F0E1",
            "#E1ECE7", "#EFF7F3", "#D0E2D9", "#E1EDE7",
            "#F5FBF8", "#EAF5F0", "#D2EFE2",
            "#0D9488", "#DDF3F1", "#115E59", "#AFCBBF",
            ["#059669", "#0D9488", "#0EA5E9", "#84CC16", "#F59E0B", "#64748B"],
            [0x10B981, 0xF59E0B, 0x3B82F6, 0xEF4444, 0x06B6D4, 0xEC4899, 0x84CC16, 0xF97316, 0x0EA5E9],
            "#064E3B"),

        new("Sunset", "#EA580C", "#E11D48",
            "#EA580C", "#C2410C", "#9A3412", "#FFEBDF", "#9A3412", "#FFE0CF",
            "#F1E7E2", "#FBF4F0", "#EAD8CE", "#F1E4DD",
            "#FDF8F5", "#FCEFE8", "#FFDFCD",
            "#E11D48", "#FFE4E9", "#9F1239", "#D9C0B4",
            ["#EA580C", "#E11D48", "#F59E0B", "#0EA5E9", "#10B981", "#64748B"],
            [0xF97316, 0x3B82F6, 0x10B981, 0xE11D48, 0xF59E0B, 0x06B6D4, 0x84CC16, 0xEC4899, 0x0EA5E9],
            "#C2410C"),

        new("Graphite Dark", "#0F172A", "#334155",
            "#0284C7", "#0369A1", "#075985", "#E0F0FB", "#075985", "#B8C2D1",
            "#E2E5EA", "#F1F3F6", "#D3D8E0", "#E3E7EC",
            "#F7F8FA", "#EEF1F5", "#DCEBF7",
            "#0D9488", "#DDF3F1", "#115E59", "#BAC2CE",
            ["#0284C7", "#0D9488", "#F59E0B", "#64748B", "#10B981", "#E11D48"],
            [0x0EA5E9, 0xF59E0B, 0x10B981, 0xEF4444, 0x8B5CF6, 0xEC4899, 0x84CC16, 0xF97316, 0x14B8A6],
            "#273449"),

        new("Indigo", "#4F46E5", "#7C3AED",
            "#4F46E5", "#4338CA", "#3730A3", "#EEF0FF", "#3730A3", "#D9D6FE",
            "#E4E6F2", "#F1F2FA", "#D9DCEA", "#E6E8F2",
            "#F7F8FD", "#EEF0FA", "#E0E4FF",
            "#7C3AED", "#F5EEFF", "#6D28D9", "#B9BEDB",
            ["#6366F1", "#8B5CF6", "#0EA5E9", "#14B8A6", "#F59E0B", "#EC4899"],
            [0x6366F1, 0xF59E0B, 0x10B981, 0xEF4444, 0x06B6D4, 0xEC4899, 0x8B5CF6, 0x84CC16, 0xF97316],
            "#3730A3"),
    ];

    // The app's look: Graphite + Paper. There is no theme picker in the UI (removed on purpose); the other
    // themes stay defined so changing the look is a one-line edit, or previewable with --theme / --page.
    public static readonly Theme Default = All[0];
    public const PageStyle DefaultPage = PageStyle.Paper;

    public static Theme Current { get; private set; } = Default;
    public static PageStyle Page { get; private set; } = DefaultPage;

    public static Theme Find(string? name) =>
        All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Default;

    public static PageStyle FindPage(string? name) =>
        Enum.TryParse<PageStyle>(name, true, out var p) ? p : DefaultPage;

    /// <summary>Call once at startup, before the main window is created.</summary>
    public static void Apply(Theme t, PageStyle page)
    {
        Page = page;
        var r = Application.Current.Resources;
        r["BrandGradient"] = Gradient(t.GradA, t.GradB);
        r["Accent"] = Brush(t.Accent);
        r["AccentHover"] = Brush(t.AccentHover);
        r["AccentPressed"] = Brush(t.AccentPressed);
        r["AccentSoft"] = Brush(t.AccentSoft);
        r["AccentInk"] = Brush(t.AccentInk);
        r["HeaderSub"] = Brush(t.HeaderSub);
        r["AppBg"] = Brush(t.AppBg);
        var (pageBase, pageGlow, pageGrid) = Backgrounds.Build(t, Page);
        r["PageBase"] = pageBase;
        r["PageGlow"] = pageGlow;
        r["PageGrid"] = pageGrid;
        r["Tint"] = Brush(t.Tint);
        r["Line"] = Brush(t.Line);
        r["Track"] = Brush(t.Track);
        r["RowAlt"] = Brush(t.RowAlt);
        r["RowHover"] = Brush(t.RowHover);
        r["RowSelected"] = Brush(t.RowSelected);
        r["Accent2"] = Brush(t.Accent2);
        r["Accent2Soft"] = Brush(t.Accent2Soft);
        r["Accent2Ink"] = Brush(t.Accent2Ink);
        r["OtherUsed"] = Brush(t.OtherUsed);

        FsNode.BarBrushes = t.Bars.Select(Brush).ToArray();
        TreemapControl.Palette = t.Treemap;
        Current = t;
    }

    public static Color ToColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush(ToColor(hex));
        b.Freeze();
        return b;
    }

    public static LinearGradientBrush Gradient(string a, string b)
    {
        var g = new LinearGradientBrush(ToColor(a), ToColor(b), new Point(0, 0), new Point(1, 1));
        g.Freeze();
        return g;
    }
}
