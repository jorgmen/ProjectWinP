# WebP Viewer

A lightweight, modern WebP image and animation viewer built with .NET 8.

## Architecture

The solution follows a strict layer separation pattern:

| Project | Layer | Purpose |
|---|---|---|
| `WebPViewer.Core` | Core | WebP decoding (libwebp P/Invoke), image pipeline, format conversion, settings |
| `WebPViewer.Shared` | Shared | ViewModels (CommunityToolkit.Mvvm), abstractions, DI registration |
| `WebPViewer.WinUI` | Presentation (Phase 1) | WinUI 3 views, Windows-specific platform services |
| `WebPViewer.Avalonia` | Presentation (Phase 2) | Avalonia 11+ views, cross-platform services |
| `WebPViewer.Core.Tests` | Tests | xUnit tests for Core layer |
| `WebPViewer.Shared.Tests` | Tests | xUnit tests for Shared layer (ViewModels) |

### Dependency Rules

```
WinUI / Avalonia → Shared → Core
Core has no project references (only NuGet: libwebp, System.*)
Shared → Core + CommunityToolkit.Mvvm + MS.Extensions.DI
```

Layer enforcement is configured in `Directory.Build.props` — any UI framework reference in Core or Shared projects produces a build error.

## Prerequisites

- .NET 8 SDK
- Windows 10 SDK (for WinUI project)
- Windows App SDK 1.6+ (for WinUI project)

## Getting Started

```bash
# Restore packages
dotnet restore

# Build Core and Shared (platform-independent)
dotnet build src/WebPViewer.Core
dotnet build src/WebPViewer.Shared

# Run tests
dotnet test

# Build WinUI app (Windows only)
dotnet build src/WebPViewer.WinUI
```

## Project Status

See [proposal.md](proposal.md) for the full implementation plan and sprint breakdown.
