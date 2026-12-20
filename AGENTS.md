# AGENTS.md

Guidance for coding agents working in **GPhotos Takeout Sync** (`GPhotosSyncer.sln`).

## Project Layout

- `src/GPhotosSyncer.Core` (`net10.0`, `GPhotosSyncer.Core`) — UI-less, language-neutral sync engine:
  - `TakeoutLocator.cs`: resolves `Takeout\Google Fotos` / `Google Photos` roots.
  - `PathValidator.cs`: detects source/destination path overlaps (`SameDirectory`, `DestinationInsideSource`, `SourceInsideDestination`) and throws `PathOverlapException`.
  - `FileScanner.cs`: streams files and metadata without extra per-file stat calls.
  - `SyncPlanner.cs`: merges 1..N source parts, filters sidecars/excluded folders, compares against destination, classifies orphans/conflicts, and emits structured `PlanProgress`.
  - `SyncExecutor.cs`: executes `SyncPlan` with parallel atomic copies, timestamped quarantine, and structured `SyncError` reporting.
  - `SyncOptions.cs`, `Models.cs`, `ByteFormat.cs`: shared options, plan/progress/result models, and formatting.
- `src/GPhotosSyncer.Cli` (`net10.0`, `gpsync`) — console front-end over `Core` for dry-run validation and automation.
- `src/GPhotosSyncer.App` (`net10.0-windows10.0.19041.0`, `GPhotosTakeoutSync`) — portable, unpackaged (`WindowsPackageType=None`), self-contained single-file WinUI 3 app (`Microsoft.WindowsAppSDK` 2.7.2, `CommunityToolkit.Mvvm` 8.4.2).
- `tests/GPhotosSyncer.Core.Tests` (`net10.0`, xUnit v3) — unit tests for `GPhotosSyncer.Core`.
- `build-portable.ps1` / `build-portable.bat` & `.github/workflows/release.yml` — single-file `win-x64` / `win-arm64` portable `.exe` build and GitHub Release workflow (triggered by `v*` tags).

## Commands

```powershell
# Build solution (0 warnings, 0 errors expected in Debug and Release)
dotnet build GPhotosSyncer.sln -c Debug
dotnet build GPhotosSyncer.sln -c Release

# Run unit tests
dotnet test tests/GPhotosSyncer.Core.Tests/GPhotosSyncer.Core.Tests.csproj -c Release

# Publish portable single-file executable (win-x64)
dotnet publish src/GPhotosSyncer.App/GPhotosSyncer.App.csproj -c Release -r win-x64 -o publish/GPhotosTakeoutSync --nologo

# CLI dry-run (never writes) and execution (requires --yes)
dotnet run --project src/GPhotosSyncer.Cli -- analyze --dest "<dest>" --src "<part1>" "<part2>"
dotnet run --project src/GPhotosSyncer.Cli -- sync --dest "<dest>" --src "<part1>" --yes
```

> Verify changes with `dotnet build` (`Debug` and `Release`), `dotnet test`, `dotnet publish`, and `GPhotosSyncer.Cli analyze`.

## Safety & Domain Invariants

- **Never hard-delete user files**: `SyncExecutor` only moves orphans to a per-run timestamped folder (`_SyncTrash_yyyyMMdd_HHmmss`) at the destination root.
- **Atomic file copies**: `SyncExecutor.CopyFileAsync` writes to `<dest>.synctmp`, moves into place with `overwrite: true`, preserves `LastWriteTimeUtc`, and deletes `.synctmp` on error/cancellation. `SyncPlanner` ignores `.synctmp` files and `_SyncTrash*` top folders.
- **Deletion zone protection**: Only top-level folders that actually contribute media from the merged sources form the deletion zone (`sourceTopFolders`); JSON-only album folders or destination-only folders are `Protected` unless `DeleteDestOnlyFolders` is explicitly enabled.
- **Mirror safety gate & non-persisted dangerous flags**: `DeletionMode.Mirror` degrades to `OrphanAction.Report` unless `AllPartsPresent` is true. `AllPartsPresent` and `DeleteDestOnly` are intentionally **never** persisted in `gpsync.profile.json`.
- **Cloud placeholders**: `FileScanner` skips only `FileAttributes.Hidden | FileAttributes.System` — **do not** skip `FileAttributes.ReparsePoint` (OneDrive/cloud online-only placeholders carry `ReparsePoint`).
- **Plan invalidation**: Modifying `Sources` or any `PlanInputs` property in `MainViewModel` must invalidate `_plan` / `HasPlan` so `Sync` cannot execute stale settings.

## WinUI 3 & Single-File Conventions / Pitfalls

- **Embedded localization (no `.resw`/`.pri`)**: All 11 languages live in `src/GPhotosSyncer.App/Localization/Strings.cs` so single-file builds work with zero loose resource files. Keep all 11 language dictionaries in sync when adding/editing keys. UI binds via `{Binding Loc[Key]}` for instant live language switching.
- **Localized `ComboBox`es**: In `MainView.xaml`, Language, Comparison, and Deletion `ComboBox`es bind `ItemsSource` + `SelectedItem` (`Mode=TwoWay`) + `ItemTemplate` with `{x:Bind}` and `LocalizedOption` (`INotifyPropertyChanged` refreshed on locale change) rather than inline `<ComboBoxItem>` elements, so the closed selection renders reliably on startup and updates live when switching languages.
- **Embedded window icon lifetime**: `MainWindow.TrySetWindowIcon` extracts the icon from `Environment.ProcessPath` via `[LibraryImport]` (`ExtractIconExW`) and must keep `_windowIconHandle` alive for the process lifetime because `AppWindow.SetIcon` does not duplicate the `HICON`.
- **Modern WinUI 3 APIs**:
  - Use `Window.AppWindow` directly (`AppWindow.Id`, `AppWindow.Resize`, `OverlappedPresenter` minimum size, `DisplayArea` work-area clamping).
  - Use `Microsoft.Windows.Storage.Pickers.FolderPicker(AppWindow.Id)` instead of `Windows.Storage.Pickers.FolderPicker` + `InitializeWithWindow`.
  - Use `MicaBackdrop` → `DesktopAcrylicBackdrop` → `MainView.ApplyFallbackBackground()` (`ApplicationPageBackgroundThemeBrush`) fallback; keep `RootGrid` background unset by default so backdrops show through.
  - Use native `{x:Bind}` `bool` → `Visibility` conversion (no `BoolToVisibilityConverter`), `RelayCommand(CanExecute = ...)` for footer button states, Fluent typography (`TitleTextBlockStyle`, `CaptionTextBlockStyle`) with `TextFillColorSecondaryBrush`, `ItemsUpdatingScrollMode="KeepLastItemInView"` on the activity log, and `MainWindow.Closed` → `MainViewModel.Shutdown()`.
- **MVVM Toolkit partial properties**: `MainViewModel` uses `[ObservableProperty]` on `public partial` properties (CsWinRT/AOT-safe) with `<LangVersion>latest</LangVersion>` on .NET 10. Initialize non-nullable/default properties in the constructor *before* attaching `Sources.CollectionChanged` and calling `LoadProfile()`.
- **Portable config & long paths**: `ProfileService` stores `gpsync.profile.json` in `AppContext.BaseDirectory` using an atomic `.tmp` + `File.Move(..., overwrite: true)`. `app.manifest` declares `<longPathAware>true</longPathAware>`.

## Core & Performance Conventions

- Keep `GPhotosSyncer.Core` strictly UI-free, language-neutral (emit structured `PlanProgress` / `SyncError` / `OrphanReason`, never localized strings), and cross-platform (`net10.0`).
- Use `ArrayPool<byte>.Shared` for large I/O and hashing buffers (`SyncExecutor`, `SyncPlanner`) to avoid LOH allocations.
- Propagate `CancellationToken` through scanning, hashing, planning, and execution.
- Keep `Debug` and `Release` builds at **0 warnings**.
