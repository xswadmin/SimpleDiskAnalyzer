<<<<<<< HEAD
# SimpleDiskAnalyzer
An simple disk analyzer.Completely made by AI.
=======
# ALL CODES ARE WRITTEN BY AI

# SimpleDiskAnalyzer

A fast, offline-first Windows desktop disk usage analyzer built with C# (.NET 10 WPF) and Material Design 3 styling. Zero AI features and zero external package dependencies.

## Features

- **Direct NTFS MFT Indexing**: Reads the NTFS Master File Table (`$MFT`) directly on Windows NTFS volumes (requires Administrator privileges; offers one-click elevation on launch/scan).
- **SpaceSniffer-Style Nested Treemap**: Squarified treemap with configurable nesting depth (`Ctrl+Wheel` or toolbar `-`/`+`), SpaceSniffer tonal or File Category color modes, optional drive Free Space block, click/double-click drill-down, hover tooltips, and search/size filtering (`*.mp4`, `>100MB`).
- **Size-Ordered Listings**: Synchronized folder contents list ordered by occupied size descending, plus a dedicated Largest Files view and File Types extension breakdown.
- **Snapshot Save, Load & Diff**: Save compressed `.sdasnap` binary snapshots, reload them offline at any time, export CSV reports, and compare any two snapshots (or a baseline snapshot against the current scan) to inspect Added, Removed, Grown, and Shrank items.
- **Material Design 3 UI**: Light and Dark themes with selectable accent seed palettes (`Violet`, `Ocean`, `Teal`, `Terracotta`), navigation rail, segmented buttons, filter chips, and smooth custom controls.

## Build & Run

```powershell
# Build entire solution
dotnet build SimpleDiskAnalyzer.sln -c Release

# Run unit & integration tests
dotnet run --project tests/SimpleDiskAnalyzer.Tests/SimpleDiskAnalyzer.Tests.csproj -c Release

# Launch the desktop application
dotnet run --project src/SimpleDiskAnalyzer.App/SimpleDiskAnalyzer.App.csproj -c Release
```
## Contribution & License

Gemini 4 Neon.No human included.

The project is under MIT License.
>>>>>>> refs/rewritten/github-master
