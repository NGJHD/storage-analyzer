global using System.IO;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace StorageAnalyzer;

public static class Format
{
    static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Bytes(long b)
    {
        if (b < 1024) return b + " B";
        double v = b;
        int u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        return v.ToString(v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00") + " " + Units[u];
    }
}

/// <summary>Tree depth → left margin for the Name column.</summary>
public sealed class IndentConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        new Thickness((value is int d ? d : 0) * 16, 0, 0, 0);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>ObservableCollection with bulk insert/remove that raise a single Reset for large batches.</summary>
public sealed class RowCollection : ObservableCollection<FsNode>
{
    const int BulkThreshold = 64;

    List<FsNode> List => (List<FsNode>)Items;

    public void InsertRange(int index, IList<FsNode> items)
    {
        if (items.Count <= BulkThreshold)
        {
            for (int i = 0; i < items.Count; i++) Insert(index + i, items[i]);
            return;
        }
        CheckReentrancy();
        List.InsertRange(index, items);
        RaiseReset();
    }

    public void RemoveRange(int index, int count)
    {
        if (count <= BulkThreshold)
        {
            for (int i = 0; i < count; i++) RemoveAt(index);
            return;
        }
        CheckReentrancy();
        List.RemoveRange(index, count);
        RaiseReset();
    }

    public void ReplaceAll(IEnumerable<FsNode> items)
    {
        CheckReentrancy();
        List.Clear();
        List.AddRange(items);
        RaiseReset();
    }

    void RaiseReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs("Count"));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
