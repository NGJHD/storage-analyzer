using System.ComponentModel;
using System.Windows.Media;

namespace StorageAnalyzer;

/// <summary>One file or folder in the scanned tree. Also serves as the row model for the tree grid.</summary>
public sealed class FsNode : INotifyPropertyChanged
{
    static readonly Brush FolderBrush = Frozen(0xF5, 0x9E, 0x0B);
    static readonly Brush FileBrush = Frozen(0x6B, 0x72, 0x80);
    static readonly Brush DeniedBrush = Frozen(0xC0, 0x39, 0x2B);
    static readonly Brush LinkBrush = Frozen(0x3B, 0x82, 0xF6);

    bool _isExpanded;
    internal int SortVersion = -1;

    public FsNode(string name, FsNode? parent, bool isDir)
    {
        Name = name;
        Parent = parent;
        IsDir = isDir;
        Depth = parent == null ? 0 : parent.Depth + 1;
        if (isDir) Children = new List<FsNode>();
    }

    public string Name { get; }
    public FsNode? Parent { get; }
    public bool IsDir { get; }
    public List<FsNode>? Children { get; }
    public int Depth { get; }

    /// <summary>Bytes (logical file length) in this file / folder subtree.</summary>
    public long Size { get; internal set; }
    /// <summary>Number of files in this subtree.</summary>
    public long FileCount { get; internal set; }
    /// <summary>Latest write time in the subtree (UTC).</summary>
    public DateTime LastModified { get; internal set; }
    /// <summary>When this file / folder itself was created (UTC). Default if unknown (scans saved before v3).</summary>
    public DateTime Created { get; internal set; }
    public bool AccessDenied { get; internal set; }
    /// <summary>Symlink / junction / mount point: listed but not followed.</summary>
    public bool IsLink { get; internal set; }
    /// <summary>File is another hard link to data already counted elsewhere in this scan (Size = 0).</summary>
    public bool IsHardLink { get; internal set; }
    /// <summary>OneDrive/cloud online-only placeholder: not stored on this PC.</summary>
    public bool IsCloudOnly { get; internal set; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded != value) { _isExpanded = value; Changed(nameof(IsExpanded)); } }
    }

    public bool HasChildren => Children is { Count: > 0 };

    public string FullPath => Parent == null ? Name : Path.Join(Parent.FullPath, Name);

    // ---- display ----
    public string SizeText => Format.Bytes(Size);
    public double Percent => Parent == null ? 100 : Parent.Size == 0 ? 0 : Size * 100.0 / Parent.Size;
    public string PercentText => Percent.ToString("0.0") + "%";
    public string FilesText => IsDir ? FileCount.ToString("N0") : "";
    public string ModifiedText => LastModified == default ? "" : LastModified.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string Glyph => AccessDenied ? "" : IsLink || IsHardLink ? "" : IsCloudOnly ? ""
                        : IsDir ? "" : "";
    public Brush IconBrush => AccessDenied ? DeniedBrush : IsLink || IsHardLink || IsCloudOnly ? LinkBrush
                            : IsDir ? FolderBrush : FileBrush;
    /// <summary>Usage-bar colour, cycling with tree depth so levels are easy to tell apart.</summary>
    public Brush BarBrush => BarBrushes[Depth % BarBrushes.Length];
    /// <summary>Set by <see cref="Themes.Apply"/>.</summary>
    public static Brush[] BarBrushes { get; set; } = [Frozen(0x25, 0x63, 0xEB)];

    public string? Tip => AccessDenied ? "Access denied – contents not counted"
                        : IsLink ? "Link / junction – not followed (avoids double counting)"
                        : IsHardLink ? "Hard link – the same data is already counted at another path, so it uses no extra space"
                        : IsCloudOnly ? "Online-only (cloud) file – not stored on this PC, so it uses no local space"
                        : null;

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    /// <summary>Re-read every display property (after sizes change).</summary>
    public void Refresh() => Changed(string.Empty);

    static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }
}
