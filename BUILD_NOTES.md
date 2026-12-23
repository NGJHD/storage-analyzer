# Build Notes

## Stack
- C# WPF, **.NET 10** (`net10.0-windows`), no NuGet packages.
- Build: `dotnet build` · Run: `dotnet run` · Release exe: `dotnet publish -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`
- `StorageAnalyzer.exe <folder>` scans that folder on launch (used for screenshot testing). That scan also overwrites the user's saved scan, so delete `last-scan.bin` after testing.

## Files
- `Scanner.cs` – `FileSystemEnumerable` scan, parallel for the top 3 levels. Access-denied folders are flagged (`AccessDenied`), not fatal.
- `FsNode.cs` – tree node, **also the grid row model** (display props live here).
- `MainWindow.xaml(.cs)` – UI. The tree is a **flattened DataGrid** (`RowCollection`): expanding inserts rows, collapsing removes them. WPF has no TreeListView.
- `TreemapControl.cs` – squarified, cushion-shaded treemap rendered into a `WriteableBitmap`.
- `ScanCache.cs` – saves and loads the last scan (`%LOCALAPPDATA%\StorageAnalyzer\last-scan.bin`, GZip + BinaryWriter, pre-order). **Bump `Version` if the format changes.** The save runs inside the scan task, before the UI gets the tree; after a delete, the tree is re-saved on window close. Never save from a background thread while the UI owns the tree (sorting and deleting mutate it).
- `Themes.cs` – colour themes. `Apply` swaps the brushes in `Application.Resources`, so **themed colours must use `DynamicResource`**: a `StaticResource` or a hex value won't change with the theme. It also sets `FsNode.BarBrushes` and `TreemapControl.Palette`, plus the page background.
- `Backgrounds.cs` – page background styles (Plain / Paper / Midnight). Each style is three stacked layers behind the window content: `PageBase`, `PageGlow`, `PageGrid`. The Paper tile is generated in code and must stay seamless (the noise wraps at the tile edge). `--page <style>` previews a different style. The Paper texture was deliberately made strong, because the subtle first version wasn't visible in the narrow gaps between the cards. Each theme's `Caption` (title bar) must differ from `GradA`, or the title bar merges into the header. The look is fixed to **Graphite + Paper** (`Themes.Default` / `DefaultPage`). The user asked for the theme picker to be removed, so don't add it back unasked. The other themes are kept for `--theme <name>` previews.
- `LogoMark.cs` – vector copy of the app icon that follows the theme. The `.ico` file is static.
- `App.xaml` – the whole theme (buttons, combo, scrollbars, menus, tooltips).

## Gotchas
- WPF implicit usings do **not** include `System.IO`: there is a `global using System.IO;` in `Helpers.cs`.
- `EnumerationOptions.AttributesToSkip` defaults to Hidden|System. It is set to 0 or sizes come out too small.
- Junctions/symlinks are skipped (`LinkTarget != null`) to avoid loops and double counting. OneDrive placeholders are reparse points too, but have no LinkTarget, so they are still scanned.
- Sorting is lazy per node (`SortVersion`), so nothing re-sorts the whole tree.
- Large insert/remove batches raise one `Reset`. Per-item events make huge folders crawl.
- Card shadows: put the shadow on an empty sibling `CardShadowLayer` Border behind the card, never on the card itself, or the DataGrid renders through the effect and scrolling slows down.
- The title bar colour is set with `DwmSetWindowAttribute` (attributes 35/36). This only works on Windows 11 and is silently ignored on Windows 10.
- Delete goes to the Recycle Bin via `Microsoft.VisualBasic.FileIO.FileSystem` (part of the shared framework).
- **Sizes must be space actually used, not the file's length.** Before this fix, a full-drive scan could add up to more than the drive's capacity. The extra came from:
  - hard links, which counted the same data more than once (the biggest share);
  - OneDrive online-only, sparse and compressed files.

  The scanner now:
  - uses `GetCompressedFileSizeW` for files marked sparse, compressed or online-only. Those attributes come free with the folder listing, so normal files cost nothing extra;
  - opens files of **1 MB or more** to read their link count, so each hard-linked file is counted once. Later paths get `IsHardLink` and size 0. This adds about 20% to scan time; checking every file would be much slower.
- Created time comes free with the folder listing (`FileSystemEntry.CreationTimeUtc`), so it costs no extra I/O, only 8 bytes per node. It is stored as `FsNode.Created` (cache v3). v2 caches still load without it, and `FileRanker.CreatedOrModified` then falls back to the modified time. "Recent big files" ranks by created time: copying a file gives it a new created time, while a move within the same drive keeps the old one.
- `TreeHeader` has its own template with a sort arrow (Segoe Fluent E70E/E70D), shared by the folder tree and both file lists.
- Replacing a DataGrid's `ItemsSource` clears its sort and every column's `SortDirection`. `SetFileItems` reads the sort first and restores it afterwards, so the file lists stay sorted after a delete.
- A delete shrinks every parent folder, so `FinishRemove` re-sorts the tree when it is sorted by Size or Files.
- Folder "Modified" ignores timestamps more than a day in the future. A single file dated 2107 was making every parent folder show 2107.
- Passing a drive root on the command line: `"C:\"` is parsed by Windows as `C:"` (the backslash escapes the quote). Use `C:\.` instead.
- Screenshots of the running app: use `PrintWindow` (flag 2). `SetForegroundWindow` + CopyFromScreen gets blocked.
- README screenshots: scan a demo folder of **sparse** files (`fsutil sparse setflag` + `SetLength`), never real user folders, which would leak installed software and paths.
- If the user has the app open, `bin\` is locked: build with `-o <other dir>`; don't kill their process.
- Icon: edit `tools/make-icon.ps1` (vector WPF drawing) and rerun it; it writes `Assets/app.ico` and `Assets/logo.png`.
- Folder grid uses `SelectionMode="Extended"`. Delete and the context menu act on `SelectedNodes()` (root and items whose ancestor is also selected are dropped). Use `RemoveNode(n, finish: false)` + one `FinishRemove` for batches.
- Releases: see `RELEASE_GUIDE.md`. `publish/` and release zips are not committed.
- `STANDARD.MD` is local-only (gitignored): never commit it.
