# Build Notes

## Stack
- C# WPF, **.NET 10** (`net10.0-windows`), no NuGet packages.
- Build: `dotnet build` · Run: `dotnet run` · Release exe: `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true`
- `StorageAnalyzer.exe <folder>` scans that folder on launch (used for screenshot testing).

## Files
- `Scanner.cs` – `FileSystemEnumerable` scan, parallel for the top 3 levels. Access-denied folders are flagged (`AccessDenied`), not fatal.
- `FsNode.cs` – tree node, **also the grid row model** (display props live here).
- `MainWindow.xaml(.cs)` – UI. The tree is a **flattened DataGrid** (`RowCollection`): expanding inserts rows, collapsing removes them. WPF has no TreeListView.
- `TreemapControl.cs` – squarified, cushion-shaded treemap rendered into a `WriteableBitmap`.
- `App.xaml` – the whole theme (buttons, combo, scrollbars, menus, tooltips).

## Gotchas
- WPF implicit usings do **not** include `System.IO`: there is a `global using System.IO;` in `Helpers.cs`.
- `EnumerationOptions.AttributesToSkip` defaults to Hidden|System. It is set to 0 or sizes come out too small.
- Junctions/symlinks are skipped (`LinkTarget != null`) to avoid loops and double counting. OneDrive placeholders are reparse points too, but have no LinkTarget, so they are still scanned.
- Sorting is lazy per node (`SortVersion`), so nothing re-sorts the whole tree.
- Large insert/remove batches raise one `Reset`. Per-item events make huge folders crawl.
- Don't put `DropShadowEffect` on cards that contain the DataGrid: it makes scrolling slow.
- Delete goes to the Recycle Bin via `Microsoft.VisualBasic.FileIO.FileSystem` (part of the shared framework).
- Sizes are logical file length, not size on disk; hard links are counted twice.
- Screenshots of the running app: use `PrintWindow` (flag 2). `SetForegroundWindow` + CopyFromScreen gets blocked.
- README screenshots: scan a demo folder of **sparse** files (`fsutil sparse setflag` + `SetLength`), never real user folders, which would leak installed software and paths.
- If the user has the app open, `bin\` is locked: build with `-o <other dir>`; don't kill their process.
- Icon: edit `tools/make-icon.ps1` (vector WPF drawing) and rerun it; it writes `Assets/app.ico` and `Assets/logo.png`.
- `STANDARD.MD` is local-only (gitignored): never commit it.
