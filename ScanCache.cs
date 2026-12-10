using System.IO.Compression;

namespace StorageAnalyzer;

public sealed record ScanSnapshot(FsNode Root, DateTime ScannedAtUtc, TimeSpan Duration, int DeniedCount);

/// <summary>
/// Saves / loads the last scan so the app opens with results instead of rescanning.
/// Format: GZip'd BinaryWriter stream, nodes written pre-order. Bump <see cref="Version"/> when the layout changes:
/// old files are then ignored, never misread.
/// </summary>
public static class ScanCache
{
    const int Magic = 0x314E4153;   // "SAN1"
    const int Version = 3;   // v3: adds created time · v2: sizes are on-disk (v1 saved over-counted logical sizes)
    const int OldestReadable = 2;   // v2 loads fine, just without created times

    static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StorageAnalyzer");

    public static string FilePath => Path.Combine(Dir, "last-scan.bin");

    public static bool Exists => File.Exists(FilePath);

    /// <summary>Writes atomically (temp file + move). Must not run while the tree is being mutated.</summary>
    public static void Save(ScanSnapshot s)
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
        using (var w = new BinaryWriter(gz))
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write(s.ScannedAtUtc.Ticks);
            w.Write(s.Duration.Ticks);
            w.Write(s.DeniedCount);
            WriteNode(w, s.Root);
        }
        File.Move(tmp, FilePath, overwrite: true);
    }

    public static bool TrySave(ScanSnapshot s)
    {
        try { Save(s); return true; }
        catch { return false; }
    }

    /// <summary>Returns null if there is no cache or it is unreadable / from another format version.</summary>
    public static ScanSnapshot? TryLoad()
    {
        if (!Exists) return null;
        try
        {
            using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var r = new BinaryReader(gz);
            if (r.ReadInt32() != Magic) return null;
            int version = r.ReadInt32();
            if (version < OldestReadable || version > Version) return null;
            var at = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
            var duration = TimeSpan.FromTicks(r.ReadInt64());
            int denied = r.ReadInt32();
            var root = ReadNode(r, null, hasCreated: version >= 3);
            return new ScanSnapshot(root, at, duration, denied);
        }
        catch
        {
            try { File.Delete(FilePath); } catch { }   // corrupt: drop it so we don't retry every launch
            return null;
        }
    }

    static void WriteNode(BinaryWriter w, FsNode n)
    {
        w.Write((byte)((n.IsDir ? 1 : 0) | (n.AccessDenied ? 2 : 0) | (n.IsLink ? 4 : 0) |
                       (n.IsHardLink ? 8 : 0) | (n.IsCloudOnly ? 16 : 0)));
        w.Write(n.Name);
        w.Write(n.Size);
        w.Write(n.FileCount);
        w.Write(n.LastModified.Ticks);
        w.Write(n.Created.Ticks);
        if (!n.IsDir) return;
        var kids = n.Children!;
        w.Write(kids.Count);
        for (int i = 0; i < kids.Count; i++) WriteNode(w, kids[i]);
    }

    static FsNode ReadNode(BinaryReader r, FsNode? parent, bool hasCreated)
    {
        byte f = r.ReadByte();
        var n = new FsNode(r.ReadString(), parent, (f & 1) != 0)
        {
            AccessDenied = (f & 2) != 0,
            IsLink = (f & 4) != 0,
            IsHardLink = (f & 8) != 0,
            IsCloudOnly = (f & 16) != 0,
            Size = r.ReadInt64(),
            FileCount = r.ReadInt64(),
            LastModified = new DateTime(r.ReadInt64(), DateTimeKind.Utc),
        };
        if (hasCreated) n.Created = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
        if (n.IsDir)
        {
            int count = r.ReadInt32();
            n.Children!.Capacity = count;
            for (int i = 0; i < count; i++) n.Children.Add(ReadNode(r, n, hasCreated));
        }
        return n;
    }
}
