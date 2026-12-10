using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StorageAnalyzer;

/// <summary>Builds an <see cref="FsNode"/> tree for a folder. Thread-safe progress counters can be polled while it runs.</summary>
public sealed class Scanner(CancellationToken ct)
{
    public long FilesScanned;
    public long BytesScanned;
    public int DeniedCount;
    public volatile string CurrentPath = "";

    // Parallelise the top few levels only; deeper levels run sequentially inside those tasks.
    const int ParallelLevels = 3;

    // ---- "size on disk" handling ----
    // Cloud placeholders (OneDrive online-only) occupy ~nothing locally.
    const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000, RecallOnOpen = (FileAttributes)0x40000;
    const FileAttributes CloudOnly = RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline;
    // Sparse / NTFS-compressed files: real allocation differs from length.
    const FileAttributes Shrunk = FileAttributes.SparseFile | FileAttributes.Compressed;
    // Hard links: the same data under several paths. Checking needs a file open, so only files this big are
    // checked (measured: small linked files add little, and checking everything would slow scans a lot).
    const long HardLinkCheckMin = 1 << 20;
    readonly ConcurrentDictionary<(uint Volume, ulong Index), byte> _linkedSeen = new();
    readonly DateTime _futureCutoff = DateTime.UtcNow.AddDays(1);

    static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false,   // we catch and count access-denied ourselves
        AttributesToSkip = 0,         // default skips Hidden|System – we want everything
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    readonly record struct Entry(string Name, bool IsDir, long Length, DateTime Modified, DateTime Created, FileAttributes Attr);

    public FsNode Scan(string rootPath)
    {
        var full = Path.GetFullPath(rootPath);
        var root = new FsNode(full, null, true);
        try { root.LastModified = Directory.GetLastWriteTimeUtc(full); } catch { }
        try { root.Created = Directory.GetCreationTimeUtc(full); } catch { }
        ScanDir(root, full, 0);
        return root;
    }

    void ScanDir(FsNode node, string path, int level)
    {
        ct.ThrowIfCancellationRequested();
        CurrentPath = path;

        List<Entry> entries;
        try
        {
            entries = new FileSystemEnumerable<Entry>(path,
                (ref FileSystemEntry e) => new Entry(e.FileName.ToString(), e.IsDirectory, e.Length,
                                                     e.LastWriteTimeUtc.UtcDateTime, e.CreationTimeUtc.UtcDateTime,
                                                     e.Attributes),
                Options).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            node.AccessDenied = true;
            Interlocked.Increment(ref DeniedCount);
            return;
        }

        var subdirs = new List<(FsNode Node, string Path)>();
        long size = 0, files = 0;
        DateTime latest = node.LastModified <= _futureCutoff ? node.LastModified : default;

        foreach (var e in entries)
        {
            var child = new FsNode(e.Name, node, e.IsDir) { LastModified = e.Modified, Created = e.Created };
            node.Children!.Add(child);
            if (e.IsDir)
            {
                var childPath = Path.Join(path, e.Name);
                if ((e.Attr & FileAttributes.ReparsePoint) != 0 && IsLink(childPath))
                {
                    child.IsLink = true;
                    continue;
                }
                subdirs.Add((child, childPath));
            }
            else
            {
                long len = e.Length;
                if ((e.Attr & CloudOnly) != 0)
                {
                    child.IsCloudOnly = true;
                    len = OnDiskSize(Path.Join(path, e.Name), len);
                }
                else if ((e.Attr & Shrunk) != 0)
                    len = OnDiskSize(Path.Join(path, e.Name), len);

                if (len >= HardLinkCheckMin && IsRepeatHardLink(Path.Join(path, e.Name)))
                {
                    child.IsHardLink = true;   // same data already counted at another path
                    len = 0;
                }

                child.Size = len;
                child.FileCount = 1;
                size += len;
                files++;
                // a file with a bogus future timestamp shouldn't make every parent folder "modified in 2107"
                if (e.Modified > latest && e.Modified <= _futureCutoff) latest = e.Modified;
            }
        }

        Interlocked.Add(ref FilesScanned, files);
        Interlocked.Add(ref BytesScanned, size);

        if (level < ParallelLevels && subdirs.Count > 1)
            Parallel.ForEach(subdirs, new ParallelOptions { CancellationToken = ct },
                s => ScanDir(s.Node, s.Path, level + 1));
        else
            foreach (var s in subdirs) ScanDir(s.Node, s.Path, level + 1);

        foreach (var (c, _) in subdirs)
        {
            size += c.Size;
            files += c.FileCount;
            if (c.LastModified > latest) latest = c.LastModified;
        }
        node.Size = size;
        node.FileCount = files;
        node.LastModified = latest;
    }

    /// <summary>Bytes actually allocated (sparse / compressed / cloud files). Falls back to the length on error.</summary>
    static long OnDiskSize(string file, long fallback)
    {
        uint lo = GetCompressedFileSizeW(file, out uint hi);
        if (lo == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) return fallback;
        return ((long)hi << 32) | lo;
    }

    /// <summary>True if this file has several hard links and another of them was already counted in this scan.</summary>
    bool IsRepeatHardLink(string file)
    {
        // access 0 = attributes only (no read, never triggers a cloud download); share everything
        using var h = CreateFileW(file, 0, 7, IntPtr.Zero, 3 /* OPEN_EXISTING */,
                                  0x02000000 /* BACKUP_SEMANTICS */ | 0x00200000 /* OPEN_REPARSE_POINT */, IntPtr.Zero);
        if (h.IsInvalid || !GetFileInformationByHandle(h, out var info) || info.NumberOfLinks < 2) return false;
        var key = (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
        return !_linkedSeen.TryAdd(key, 0);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetCompressedFileSizeW(string fileName, out uint fileSizeHigh);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
                                             uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation info);

    [StructLayout(LayoutKind.Sequential)]
    struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    /// <summary>True for symlinks, junctions and mount points. OneDrive/cloud placeholders are reparse points too but have no link target, so they are still scanned.</summary>
    static bool IsLink(string dir)
    {
        try { return new DirectoryInfo(dir).LinkTarget != null; }
        catch { return true; }
    }
}
