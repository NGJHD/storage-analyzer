namespace StorageAnalyzer;

/// <summary>One row in the "Recent big files" / "Biggest files" lists.</summary>
public sealed class FileEntry
{
    readonly bool _byCreated;

    public FileEntry(FsNode node, int rank, long largest, bool byCreated)
    {
        Node = node;
        _byCreated = byCreated;
        Rank = rank;
        BarPercent = largest == 0 ? 0 : node.Size * 100.0 / largest;
    }

    public FsNode Node { get; }
    public int Rank { get; }
    /// <summary>Size relative to the largest file in the same list.</summary>
    public double BarPercent { get; }

    public string Name => Node.Name;
    public string Folder => Node.Parent?.FullPath ?? "";
    public string SizeText => Node.SizeText;
    /// <summary>The date the list shows and sorts by: created (recent list) or modified (biggest list).</summary>
    public DateTime When => _byCreated ? FileRanker.CreatedOrModified(Node) : Node.LastModified;
    public string DateText => When == default ? "" : When.ToLocalTime().ToString("d MMM yyyy");
    public string AgeText => When == default ? "" : Ago(When);
    public string Glyph => Node.Glyph;
    public System.Windows.Media.Brush IconBrush => Node.IconBrush;
    public string Tip => Node.FullPath;

    static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        if (d.TotalHours < 1) return "just now";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} h ago";
        int days = (int)d.TotalDays;
        if (days == 1) return "yesterday";
        if (days < 60) return $"{days} days ago";
        if (days < 730) return $"{days / 30} months ago";
        return $"{days / 365} years ago";
    }
}

/// <summary>Finds the largest files in a scanned tree in a single pass.</summary>
public static class FileRanker
{
    public const int RecentCount = 30;
    public const int RecentDays = 30;
    public const long RecentMinSize = 1L << 30;   // 1 GB
    public const int BiggestCount = 100;

    /// <summary>Created time, or the modified time for scans saved before created times were recorded.</summary>
    public static DateTime CreatedOrModified(FsNode n) => n.Created != default ? n.Created : n.LastModified;

    public static (List<FileEntry> Recent, List<FileEntry> Biggest) Compute(FsNode root)
    {
        var now = DateTime.UtcNow;
        var since = now.AddDays(-RecentDays);
        var future = now.AddDays(1);   // ignore files with bogus future timestamps
        var recent = new PriorityQueue<FsNode, long>();
        var biggest = new PriorityQueue<FsNode, long>();

        var stack = new Stack<FsNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (n.Children != null)
            {
                foreach (var c in n.Children) stack.Push(c);
                continue;
            }
            if (n.IsDir || n.Size <= 0) continue;
            Offer(biggest, n, BiggestCount);
            if (n.Size >= RecentMinSize && CreatedOrModified(n) is var when && when >= since && when <= future)
                Offer(recent, n, RecentCount);
        }
        return (Ranked(recent, byCreated: true), Ranked(biggest, byCreated: false));
    }

    /// <summary>Keep the <paramref name="max"/> largest in a min-heap.</summary>
    static void Offer(PriorityQueue<FsNode, long> heap, FsNode n, int max)
    {
        if (heap.Count < max) heap.Enqueue(n, n.Size);
        else if (heap.TryPeek(out _, out var smallest) && n.Size > smallest) heap.EnqueueDequeue(n, n.Size);
    }

    static List<FileEntry> Ranked(PriorityQueue<FsNode, long> heap, bool byCreated)
    {
        var nodes = new List<FsNode>(heap.Count);
        while (heap.Count > 0) nodes.Add(heap.Dequeue());
        nodes.Reverse();   // largest first
        long largest = nodes.Count > 0 ? nodes[0].Size : 0;
        return nodes.Select((n, i) => new FileEntry(n, i + 1, largest, byCreated)).ToList();
    }
}
