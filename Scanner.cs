using System.IO.Enumeration;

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

    static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false,   // we catch and count access-denied ourselves
        AttributesToSkip = 0,         // default skips Hidden|System – we want everything
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    readonly record struct Entry(string Name, bool IsDir, long Length, DateTime Modified, FileAttributes Attr);

    public FsNode Scan(string rootPath)
    {
        var full = Path.GetFullPath(rootPath);
        var root = new FsNode(full, null, true);
        try { root.LastModified = Directory.GetLastWriteTimeUtc(full); } catch { }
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
                                                     e.LastWriteTimeUtc.UtcDateTime, e.Attributes),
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
        DateTime latest = node.LastModified;

        foreach (var e in entries)
        {
            var child = new FsNode(e.Name, node, e.IsDir) { LastModified = e.Modified };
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
                child.Size = e.Length;
                child.FileCount = 1;
                size += e.Length;
                files++;
                if (e.Modified > latest) latest = e.Modified;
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

    /// <summary>True for symlinks, junctions and mount points. OneDrive/cloud placeholders are reparse points too but have no link target, so they are still scanned.</summary>
    static bool IsLink(string dir)
    {
        try { return new DirectoryInfo(dir).LinkTarget != null; }
        catch { return true; }
    }
}
