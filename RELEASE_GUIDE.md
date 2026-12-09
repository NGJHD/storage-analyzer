# Release Guide

How to publish a new version to GitHub Releases. Run everything in PowerShell from the repo folder.

1. **Bump the version** in `StorageAnalyzer.csproj`: `<Version>1.1.0</Version>`.
   Bigger features → middle number (1.1.0), small fixes → last number (1.0.1).

2. **Commit and push** your changes:
   ```powershell
   git add -A
   git commit -m "Describe what changed"
   git push
   ```

3. **Build the exe** (close the app first if it's running):
   ```powershell
   $v = "1.1.0"   # same as in the csproj
   dotnet publish -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
   Compress-Archive publish\StorageAnalyzer.exe "StorageAnalyzer-v$v-win-x64.zip" -Force
   ```

4. **Create the release** (tags the current commit and uploads the zip):
   ```powershell
   gh release create "v$v" "StorageAnalyzer-v$v-win-x64.zip" --title "v$v" --notes "What changed in this version"
   ```

5. **Clean up**:
   ```powershell
   Remove-Item "StorageAnalyzer-v$v-win-x64.zip"; Remove-Item -Recurse publish
   ```

Notes
- The exe needs the **.NET 10 Desktop Runtime** on the user's PC (Windows prompts with a download link if it's missing).
- `gh` must be logged in: `gh auth status`, or `gh auth login` once.
- Made a mistake? `gh release delete v1.1.0 --cleanup-tag`, then redo step 4.
