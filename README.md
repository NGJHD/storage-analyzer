# Storage Analyzer

![Storage Analyzer](docs/screenshot.png)

A fast, good-looking disk usage analyzer for Windows. Scan a drive or any folder to see what is taking up the space, then clean it up from the same window.

- **Sortable folder tree.** It shows each item's size, share of its parent, file count and modified date.
- **Treemap.** A cushion-shaded map shows every file as a block, coloured by file type. Click to find a file, double-click to zoom in.
- **Big-file lists.** *Recent big files* lists the 30 largest over 1 GB from the last 30 days. *Biggest files* lists the 100 largest overall.
- **Accurate sizes.** It counts the space actually used on disk: OneDrive online-only files count as 0, and hard links are counted once.
- **Safe cleanup.** Right-click to open, reveal or copy a path, or move an item to the Recycle Bin. It always asks first.
- **Remembers your last scan**, so reopening the app is instant.

## Usage

### Install

Download `StorageAnalyzer-vX.Y.Z-win-x64.zip` from the [latest release](../../releases/latest), unzip it anywhere and run **`StorageAnalyzer.exe`**. It needs Windows 10/11 and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

### Using it

1. Pick a drive and click **Scan drive**, or click **Scan folder…** to choose any folder.
2. Explore the **folder tree**:
   - Click a column header to sort (Size, % of parent, Files, Modified).
   - Double-click a folder, or use ← / → / Enter, to expand or collapse it.
3. Explore the **treemap**:
   - Each block is a file, coloured by file type (see the legend).
   - Click a block to find it in the tree. Double-click to zoom into a folder; **Up** zooms back out.
4. Switch the right-hand panel to **Recent big files** (the 30 largest files over 1 GB created in the last 30 days) or **Biggest files** (the 100 largest files overall). Click a file to find it in the tree; double-click to open it.
5. **Right-click** any item (tree, treemap or file list) to open it, show it in Explorer, copy its path, zoom the treemap there, or move it to the Recycle Bin.
6. Press **Delete** to move the selected item to the Recycle Bin. It always asks first.
7. Some system folders need administrator rights. Click **Run as admin** to include them.

The app remembers your last scan and shows it the next time you open it. A badge shows how old it is ("Saved scan · 3 h ago"), and **Scan** gets fresh results. The saved result is stored in `%LOCALAPPDATA%\StorageAnalyzer\last-scan.bin`.

You can also start a scan from the command line: `StorageAnalyzer.exe "D:\Some Folder"`

**Notes:**
- Sizes show the space actually used on disk:
  - OneDrive online-only files count as 0 (cloud icon), because they aren't stored on your PC.
  - Sparse and compressed files count what they really occupy.
  - Hard-linked files (the same data under several paths) are counted once; the other paths show a link icon.
- Symlinks and junctions are listed but not followed.

## For Developers

- C# / WPF on .NET 10, no NuGet dependencies.
- Build: `dotnet build` · Run: `dotnet run`
- Single-file exe: `dotnet publish -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`
- The app icon is generated from vector code: `powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1`

| File | Purpose |
| --- | --- |
| `Scanner.cs` | Parallel file system scan into an `FsNode` tree |
| `FsNode.cs` | Tree node and grid row model |
| `MainWindow.xaml(.cs)` | UI; the tree is a flattened, virtualized DataGrid |
| `FileLists.cs` | Finds the recent big files and biggest files in one pass over the tree |
| `TreemapControl.cs` | Squarified, cushion-shaded treemap rendered to a bitmap |
| `App.xaml` | Theme and control styles |

See `BUILD_NOTES.md` for implementation gotchas.
