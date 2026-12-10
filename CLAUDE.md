# Storage Analyzer

A WPF disk usage analyzer for Windows (C#, .NET 10, no NuGet packages). It has a sortable folder tree on the left. The right side has tabs for a treemap, recent big files and the biggest files.

Read `BUILD_NOTES.md` before changing code: it covers the architecture, each file's role and the known gotchas. `RELEASE_GUIDE.md` covers publishing to GitHub Releases.

## Building

- While working: `dotnet build` to check that it compiles.
- **At the end of every task, build the release version**, not just Debug. Close any copy of the app you started first, then run both:
  ```powershell
  dotnet build -c Release
  dotnet publish -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
  ```
  The build updates `bin\Release\net10.0-windows\StorageAnalyzer.exe`, which the user runs. The publish writes to `bin\Release\net10.0-windows\win-x64\` instead, so on its own it leaves that exe stale. Then check that both exes have new timestamps and report their paths.
  The publish also gives `publish\StorageAnalyzer.exe`, a single framework-dependent file (under 1 MB). Don't make it self-contained: that version is about 130 MB. If the user has that exe open, the file is locked. Publish to another folder, and don't close their app.
- `publish/`, `bin/`, `obj/` and release zips are gitignored.

## Testing in the running app

- `StorageAnalyzer.exe <folder>` scans a folder on launch. Without arguments, the app reopens the last saved scan (`%LOCALAPPDATA%\StorageAnalyzer\last-scan.bin`). That makes the user's saved scan an easy way to check UI changes.
- A command-line scan overwrites the user's saved scan. Prefer the saved scan, or tell the user before you replace it.
- Take screenshots with `PrintWindow` (flag 2). A screen copy picks up whatever window is on top.
- Use UI Automation to switch tabs or click buttons (the controls have `x:Name`s, which show up as AutomationIds).
- Only close app instances that you started (by process id).

## UI style

- The look is fixed: **Graphite theme + Paper background**. There is no theme picker; don't add one back.
- The UI should look polished and have strong contrast. No purple accents, no dot textures.
- Use `DynamicResource` for colours that come from the theme (see `Themes.cs`).
- New panels should reuse the styles in `App.xaml` and `MainWindow.xaml`: `Card` + `CardShadowLayer`, `TreeHeader`/`TreeCell`, `RowTemplate`, `TabBtn`, `GhostBtn`.

## Repo rules

- Commit only when asked. `STANDARD.MD` is local-only: never commit it.
- Keep `README.md` (usage + file table) and `BUILD_NOTES.md` up to date when features or files change.
