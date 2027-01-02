# WebP Viewer — Technical Proposal & Implementation Plan

## 1. Overview

This document describes the approved architecture and implementation plan for a specialized WebP image and animation viewer. The team has selected **Option C — .NET Core with a pluggable UI layer**:

| Attribute | Decision |
|---|---|
| Language | C# 12 / .NET 8+ |
| Phase 1 UI | **WinUI 3** (Windows App SDK) |
| Phase 2 UI | **Avalonia 11+** (cross-platform: Windows, Linux, macOS) |
| WebP Decoding | `libwebp` via P/Invoke (.NET Core class library) |
| Phase 1 Packaging | MSIX (sideload or WinGet) |
| Phase 2 Packaging | Per-OS (MSIX, `.deb`/Flatpak, `.dmg`) |
| Phase 1 Target | Windows 10 1809+ |
| Phase 2 Target | Windows, Linux, macOS |

---

## 2. Team Decisions (resolved)

The following questions were raised during the proposal phase and have been answered by the team:

| # | Question | Decision |
|---|---|---|
| 1 | Phase 2 UI framework | **Avalonia 11+** — first-class Linux support; XAML model close to WinUI. |
| 2 | Phase 1 UI framework | **WinUI 3** — modern (Mica, Acrylic, WinUI controls). |
| 3 | Shell integration depth | **"Open with…" is sufficient** for MVP. Thumbnail handler deferred to stretch goals. |
| 4 | Phase 2 timeline | Cross-platform is a **hard requirement**, timeframe TBD. **Layer separation enforced from day one.** |
| 5 | Animated WebP at 4K | **Medium priority** for now. Software decoding via libwebp is acceptable; GPU rendering (Win2D / SkiaSharp) deferred unless perf issues arise. |
| 6 | CI/CD | **Skip in Phase 1.** Set up GitHub Actions multi-RID matrix when Phase 2 begins. |

---

## 3. Key Design Goals

1. **Sub-100 ms cold start** for a single image open.
2. **Smooth animated-WebP playback** at native frame rates (10–50 fps).
3. **Windows shell integration** — register as a handler for `.webp` via "Open with…".
4. **Minimal memory footprint** — target < 80 MB resident for a typical 4K image.
5. **Clean, modern UI** — inspired by Windows Photos, purpose-built for WebP.
6. **Strict layer separation** — Core and Shared libraries must never reference any UI framework.

---

## 4. Feature Scope

### MVP (Milestone 1)

- Open single static WebP image (drag-and-drop + file dialog + shell verb).
- Pan & zoom (mouse wheel + trackpad pinch).
- Animated WebP playback with play/pause and frame scrubbing.
- Fit-to-window / actual-size toggle.
- Dark and light theme support.

### v1.0 (Milestone 2)

- Directory browsing — next/prev image in the same folder.
- Slideshow mode with configurable interval.
- Export / "Save As" — convert images → JPG/JPEG, PNG, WebP, AVIF.
- Basic editing: crop, resize, rotate/flip.
- Keyboard shortcuts (arrows, Space, Escape, Ctrl+S, etc.).
- Window position and recent files persistence.

### Stretch Goals

- Batch conversion (folder → folder).
- EXIF / XMP metadata panel.
- Lossless WebP re-encoding with quality slider.
- Thumbnail preview in Windows Explorer (thumbnail handler COM object).

---

## 5. Architecture

### 5.1 Core Principle — Strict Layer Separation

**Nothing in the Core or Shared layers may reference any UI framework.** All UI interaction flows through well-defined interfaces and `CommunityToolkit.Mvvm` ViewModels. This makes it possible to replace the entire presentation layer without touching business logic or decoding.

### 5.2 Layer Diagram

```
┌ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ┐
│                       Presentation Layer                              │
│   (swappable — only ONE active at build time)                         │
│                                                                       │
│  ┌─────────────────────┐   ┌──────────────────────────────────────┐   │
│  │  Phase 1: WinUI 3   │   │  Phase 2: Avalonia 11+              │   │
│  │                      │   │  (Windows + Linux + macOS)           │   │
│  └────────┬────────────┘   └──────────────┬───────────────────────┘   │
│           │                               │                           │
└ ─ ─ ─ ─ ─┼─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─┼─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ┘
            │                               │
            ▼                               ▼
┌──────────────────────────────────────────────────────────────────────┐
│                     Shared Abstractions                              │
│  IImageViewerService, IWebPDecoder, IFileService, ISettingsStore     │
│  ViewModels (MVVM) — framework-agnostic (CommunityToolkit.Mvvm)      │
└──────────────────────┬───────────────────────────────────────────────┘
                       │
┌──────────────────────▼───────────────────────────────────────────────┐
│                     Core Services (.NET 8 class library)             │
│  ┌──────────────────┐  ┌──────────────┐  ┌───────────────────────┐   │
│  │  WebPDecoder      │  │ ImagePipeline │  │ FormatConverter       │   │
│  │  (libwebp interop)│  │ (decode →     │  │ (→PNG/JPG/WebP/AVIF)  │   │
│  │                   │  │  cache →      │  │                       │   │
│  │                   │  │  render-ready) │  │                       │   │
│  └──────────────────┘  └──────────────┘  └───────────────────────┘   │
└─────────────────────────────────────────────────────────────────────┘
```

### 5.3 Solution Structure

```
WebPViewer.sln
│
├── src/
│   ├── WebPViewer.Core/              ← .NET 8 class library (no UI refs)
│   │   ├── Decoding/
│   │   │   ├── IWebPDecoder.cs       ← interface: decode static + animated
│   │   │   ├── WebPDecoder.cs        ← libwebp P/Invoke implementation
│   │   │   ├── AvifImageDecoder.cs   ← AVIF via Magick.NET
│   │   │   ├── NativeInterop.cs      ← raw P/Invoke signatures
│   │   │   └── FrameCache.cs         ← LRU cache for decoded frames
│   │   ├── Services/
│   │   │   ├── IImagePipeline.cs     ← load → decode → cache → output
│   │   │   ├── ImagePipeline.cs
│   │   │   ├── FolderIndex.cs        ← images of a folder, listed in the background
│   │   │   ├── IFormatConverter.cs   ← image → PNG/JPEG/WebP/AVIF
│   │   │   └── FormatConverter.cs
│   │   ├── Models/
│   │   │   ├── WebPImage.cs          ← metadata, dimensions, frame count
│   │   │   ├── AnimationFrame.cs     ← single frame + duration
│   │   │   └── ImageFormat.cs        ← enum: WebP, Png, Jpeg, Bmp
│   │   └── Settings/
│   │       ├── ISettingsStore.cs      ← abstraction for app settings
│   │       └── JsonSettingsStore.cs   ← default file-based implementation
│   │
│   ├── WebPViewer.Shared/            ← .NET 8 class library
│   │   ├── ViewModels/
│   │   │   ├── ImageViewerViewModel.cs
│   │   │   ├── SlideshowViewModel.cs
│   │   │   └── ExportViewModel.cs
│   │   ├── Abstractions/
│   │   │   ├── IImageViewerService.cs  ← UI-facing service contracts
│   │   │   ├── IFileDialogService.cs
│   │   │   └── INavigationService.cs
│   │   └── DependencyInjection/
│   │       └── ServiceCollectionExtensions.cs
│   │
│   ├── WebPViewer.WinUI/             ← Phase 1: Windows App SDK
│   │   ├── Views/
│   │   │   ├── MainWindow.xaml       ← main viewer UI
│   │   │   ├── ImageViewerPage.xaml
│   │   │   └── ExportDialog.xaml
│   │   ├── Platform/
│   │   │   ├── WinUIFileDialogService.cs
│   │   │   └── WinUINavigationService.cs
│   │   ├── Converters/               ← XAML value converters
│   │   ├── App.xaml
│   │   ├── Package.appxmanifest      ← MSIX + "Open with" registration
│   │   └── WebPViewer.WinUI.csproj
│   │
│   └── WebPViewer.Avalonia/          ← Phase 2: Avalonia 11+
│       ├── Views/
│       │   ├── MainWindow.axaml
│       │   ├── ImageViewerView.axaml
│       │   └── ExportDialog.axaml
│       ├── Platform/
│       │   ├── AvaloniaFileDialogService.cs
│       │   └── AvaloniaNavigationService.cs
│       ├── App.axaml
│       ├── Program.cs
│       └── WebPViewer.Avalonia.csproj
│
├── tests/
│   ├── WebPViewer.Core.Tests/        ← xUnit tests for decoding, conversion
│   └── WebPViewer.Shared.Tests/      ← xUnit tests for ViewModels
│
├── Directory.Build.props             ← shared build properties; enforces no UI refs in Core/Shared
└── README.md
```

### 5.4 Technology Stack

| Layer | Technology | Notes |
|---|---|---|
| Language | C# 12 / .NET 8 | Single language across all layers |
| Core library | `net8.0` class library | No UI dependencies; portable |
| MVVM toolkit | `CommunityToolkit.Mvvm` 8.x | Framework-agnostic; works across WinUI, Avalonia |
| WebP decode | `libwebp` via P/Invoke (bundled per-RID) | Animated + static; ~1.5 MB native binary per platform |
| DI container | `Microsoft.Extensions.DependencyInjection` | Shared service registration across UI heads |
| Phase 1 UI | WinUI 3 / Windows App SDK 1.6+ | Mica/Acrylic, modern controls |
| Phase 1 packaging | MSIX | Declarative "Open with" shell integration |
| Phase 2 UI | Avalonia 11+ | SkiaSharp rendering, first-class Linux/macOS |
| Phase 2 packaging | Per-OS (MSIX, `.deb`/Flatpak, `.dmg`) | CI-driven |
| Testing | xUnit + Moq | Core and Shared layers fully unit-testable |

### 5.5 Key Interfaces

```csharp
// --- WebPViewer.Core ---

public interface IWebPDecoder
{
    WebPImage LoadMetadata(Stream stream);
    byte[] DecodeFrame(Stream stream, int frameIndex);
    IReadOnlyList<AnimationFrame> DecodeAllFrames(Stream stream);
}

public interface IImagePipeline
{
    Task<WebPImage> LoadAsync(string filePath, CancellationToken ct = default);
    Task<byte[]> GetFrameAsync(WebPImage image, int frameIndex, CancellationToken ct = default);
}

public interface IFormatConverter
{
    Task ConvertAsync(string inputPath, string outputPath, ImageFormat format, CancellationToken ct = default);
}

public interface ISettingsStore
{
    T Get<T>(string key, T defaultValue);
    void Set<T>(string key, T value);
    Task SaveAsync();
}

// --- WebPViewer.Shared ---

public interface IFileDialogService
{
    Task<string?> OpenFileAsync(IReadOnlyList<string> filters);
    Task<string?> SaveFileAsync(string defaultName, IReadOnlyList<string> filters);
}

public interface INavigationService
{
    void NavigateToViewer(string filePath);
    void NavigateToExport(string filePath);
}
```

### 5.6 Layer Dependency Rules

```
WebPViewer.WinUI      → WebPViewer.Shared → WebPViewer.Core
WebPViewer.Avalonia   → WebPViewer.Shared → WebPViewer.Core

WebPViewer.Core       → (no project refs; only NuGet: libwebp, System.*)
WebPViewer.Shared     → WebPViewer.Core + CommunityToolkit.Mvvm + MS.Ext.DI
```

> Enforced via `Directory.Build.props`: any `<PackageReference>` to `Microsoft.WindowsAppSDK`, `Avalonia`, or `Microsoft.Maui.*` in `Core` or `Shared` projects will produce a build error.

### 5.7 Risks & Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| WinUI 3 edge-case bugs (custom title bar, multi-window) | Medium | Fallback to WPF + `ModernWpf` theme; same shared layers |
| WIC does not decode animated WebP | Blocked without mitigation | Use `libwebp` P/Invoke for all decoding (static + animated) |
| libwebp native binary per RID | Build complexity | Bundle via NuGet runtime packages; defer multi-RID CI to Phase 2 |
| MSIX requires signing or sideloading | Distribution friction | Use self-signed cert for dev; plan for code signing before public release |
| Avalonia XAML ≠ WinUI XAML (minor diffs) | Phase 2 migration effort | Keep views thin (logic in VMs); document XAML dialect differences |
| 4K animated WebP may stutter (software decode) | UX on high-res displays | Background-thread frame decoding + LRU cache; GPU path deferred (medium priority) |

---

## 6. Implementation Plan

### Phase 1 — Windows MVP & v1.0

#### Sprint 1: Project Scaffold & Core Decoding (Weeks 1–2)

| Task | Details | Status |
|---|---|---|
| **1.1** Create `WebPViewer.sln` | Solution with `Core`, `Shared`, `WinUI`, and `Core.Tests` projects. Configure `Directory.Build.props` with layer enforcement. | **Completed** |
| **1.2** libwebp P/Invoke layer | Implement `NativeInterop.cs` with P/Invoke signatures for `WebPGetInfo`, `WebPDecode*`, `WebPDemuxGetFrame`, `WebPAnimDecoderGetNext`, etc. Bundle `libwebp.dll` (win-x64) as a native asset. | **Completed** (DLLs resolved & sandbox verified) |
| **1.3** `IWebPDecoder` + `WebPDecoder` | Static decode: stream → BGRA pixel buffer. Animated decode: stream → `List<AnimationFrame>` (pixels + duration per frame). | **Completed** (Full implementation verified; `IsStaticWebP` fast-path added; 35/35 unit tests green) |
| **1.4** `IImagePipeline` + `ImagePipeline` | Async load from file path; frame cache (LRU, configurable max frames). | **Completed** (Pipeline & thread-safe LRU cache built) |
| **1.5** `IFormatConverter` + `FormatConverter` | Convert decoded pixels → PNG/JPEG/WebP/AVIF using `SkiaSharp` and `Magick.NET` (AVIF). | **Completed** (Implemented using SkiaSharp) |
| **1.6** Unit tests | Test static decode, animated decode (frame count, dimensions, durations), and format conversion against sample `.webp` files. | **Completed** (FormatConverter and decoder tests passing) |

#### Sprint 2: Shared ViewModels & Abstractions (Week 3)

| Task | Details | Status |
|---|---|---|
| **2.1** `IFileDialogService`, `INavigationService` | Define UI-agnostic service contracts in `WebPViewer.Shared`. | **Completed** (Service abstractions established) |
| **2.2** `ImageViewerViewModel` | Properties: `CurrentImage`, `CurrentFrameIndex`, `IsAnimating`, `ZoomLevel`, `FitMode`. Commands: `OpenFile`, `NextFrame`, `PrevFrame`, `TogglePlay`, `ZoomIn`, `ZoomOut`, `FitToWindow`, `ActualSize`. | **Completed** (ViewModel fully implemented with bindings) |
| **2.3** `ExportViewModel` | Properties: `SourcePath`, `TargetFormat`, `TargetPath`. Commands: `Export`, `Cancel`. | **Completed** (ViewModel fully implemented) |
| **2.4** `SlideshowViewModel` | Properties: `Interval`, `IsRunning`, `CurrentFile`. Commands: `Start`, `Stop`, `Next`, `Prev`. | **Completed** (ViewModel fully implemented) |
| **2.5** DI registration helpers | `ServiceCollectionExtensions.AddWebPViewerCore()` and `.AddWebPViewerShared()`. | **Completed** (DI services registered for UI heads) |
| **2.6** Unit tests | Test VM state transitions, command execution, and property change notifications. | **Partial** (`ExportViewModel` has 5 tests. `ImageViewerViewModel` and `SlideshowViewModel` have none, see 5.17) |

#### Sprint 3: WinUI 3 Views & Shell Integration (Weeks 4–5)

| Task | Details | Status |
|---|---|---|
| **3.1** `MainWindow.xaml` | Mica backdrop, custom title bar, navigation structure. | **Completed** (Fully implemented with custom title bar, Mica backdrop, and integrated image viewing) |
| **3.2** `ImageViewerPage.xaml` | `ScrollViewer` with `Image` control (or Win2D `CanvasControl` if perf-needed). Bind to `ImageViewerViewModel`. Pan/zoom via pointer events + mouse wheel. | **Completed** (Functionality integrated directly into `MainWindow` for simplicity) |
| **3.3** Animated playback | `DispatcherTimer` ticking through frames from `ImageViewerViewModel`. Play/pause button in toolbar. Frame scrubber slider. | **Completed** (DispatcherTimer, playback controls, exact frame durations via Decoder, and autoplay implemented in `MainWindow`) |
| **3.4** Drag-and-drop | Handle `DragOver` / `Drop` on `MainWindow` to open `.webp` files. | **Completed** (Drag-and-drop handlers fully wired) |
| **3.5** File dialog integration | `WinUIFileDialogService` using `FileOpenPicker` / `FileSavePicker`. | **Completed** (Implemented `WinUIFileDialogService` and handled window handles) |
| **3.6** "Open with" shell integration | Configure `Package.appxmanifest` with `<uap:FileTypeAssociation>` for `.webp`. | **Partial** — the app is built unpackaged (`WindowsPackageType=None`), so Windows never reads the manifest, and `Assets/` is empty although the manifest needs its logos. See 5.16. Original note: (Manifest updated: `uap:Logo` pointing to `Square44x44Logo.png` and `uap:InfoTip` added; TODO comment removed) |
| **3.7** Dark / light theme | WinUI auto-detects system theme. Add toggle in settings. | **Completed** (Theme toggle button in toolbar cycles Default → Light → Dark; applies via `RequestedTheme` on root element; icon and label update dynamically) |
| **3.8** App startup | Wire DI container in `App.xaml.cs`. Handle activation via file association (args). | **Completed** (App startup scaffolded; DI configured; command-line args parsing implemented for shell verb activation) |

#### Sprint 4: Polish & v1.0 Features (Weeks 6–7)

| Task | Details | Status |
|---|---|---|
| **4.1** Directory browsing | Next/prev image buttons. Read directory contents, filter to `.webp`, sort by name. | **Completed** (`FolderIndex` lists the parent folder in the background, only when it changes (5.15); `PrevImageButton` / `NextImageButton` in toolbar wrap around with keyboard accelerators ← →; `SlideshowViewModel.Files` kept in sync) |
| **4.2** Slideshow mode | Full-screen view, configurable interval, ESC to exit. | **Completed** (Full-screen overlay using `AppWindowPresenterKind.FullScreen`; `DispatcherTimer` auto-advances; `NumberBox` interval control (1–60 s); ESC / Space exits; ← → navigate manually) |
| **4.3** Export dialog | UI for "Save As" → JPG/JPEG, PNG, WebP, AVIF. Quality slider for the lossy formats. | **Implemented on December 28; pending a test on Windows** — BMP export removed, WebP and AVIF added. See 5.9. Original note: (ExportDialog layout, data bindings, quality handling, and ViewModel tests implemented) |
| **4.4** Basic editing | Crop (rectangle selection), resize (dialog with aspect lock), rotate 90°/flip. | **Completed** (Added EditOptions applied via SkiaSharp during export; Rotate, Flip, ResizeDialog, and Canvas-based Crop rectangle UI implemented) |
| **4.5** Keyboard shortcuts | Arrows (nav), Space (play/pause), Ctrl+O (open), Ctrl+S (save/export), Ctrl+E (export), F11 (fullscreen toggle), Escape (exit fullscreen/slideshow/crop). | **Implemented on December 28; pending a test on Windows** — see 5.13. Original note: (Full keyboard shortcut set implemented in `MainWindow.xaml.cs` Task 4.5 region; F11 toggles `AppWindowPresenterKind.FullScreen`; Space triggers play/pause for animated images; ESC exits crop mode, slideshow, or fullscreen) |
| **4.6** Settings persistence | `JsonSettingsStore` — save window position, theme, recent files (last 10). | **Implemented on December 28; pending a test on Windows** — see 5.12. Original note: (`RestoreSettings()` called on first window activation; `MainWindow_Closed` saves width, height, theme, and recent-files list to JSON via `ISettingsStore`; `AddToRecentFiles()` maintains a capped 10-entry MRU list) |
| **4.8** *(Must)* Multi-format viewer — PNG | Extend `IImagePipeline` / viewer to open and display `.png` files using SkiaSharp (`SKBitmap.Decode`). Update file dialog filters and shell verb registration. | **Completed** (`SkiaImageDecoder` added to Core; `ImagePipeline` routes `.png` through Skia; file-open dialog filter and drag-and-drop accept PNG; `IndexDirectory` scans all supported formats; `FormatConverter` exports from PNG source) |
| **4.9** *(Must)* Multi-format viewer — JPEG | Extend viewer to open `.jpg` / `.jpeg` files via SkiaSharp. Include EXIF orientation auto-correction. Update file dialog filters. | **Implemented on December 28; pending a test on Windows** — see 5.10. Original note: (`.jpg`/`.jpeg` handled by `SkiaImageDecoder`; SkiaSharp applies EXIF auto-orientation automatically during `SKCodec` decode; file-open filter updated) |
| **4.10** *(Must)* Multi-format viewer — GIF | Extend viewer to open and animate `.gif` files. Decode frames and durations using SkiaSharp `SKCodec`. Reuse the existing `DispatcherTimer` animation loop. Update file dialog filters. | **Completed** (`SkiaImageDecoder.LoadMetadata` extracts frame count and per-frame durations from `SKCodec.FrameInfo`; `FrameDurationsMs` stored on `WebPImage`; `DecodeFrame` composites GIF frames respecting disposal methods; existing `DispatcherTimer` loop reused) |
| **4.11** *(Nice-to-have)* Multi-format viewer — additional SkiaSharp formats | Add support for formats natively decoded by SkiaSharp/Skia: BMP, TIFF, ICO, WBMP, PKM, KTX, ASTC, AVIF (where the installed Skia build supports it). Controlled via a feature-flag / format-capability query (`SKCodec.EncodedFormat`). | **Implemented on January 2; pending a test on Windows** — BMP, ICO and WBMP open with Skia. AVIF opens with `Magick.NET` (5.18). TIFF, PKM, KTX and ASTC were removed on January 2, because the bundled Skia cannot decode them (5.14). Original note: (Added `Tiff`, `Ico`, `Wbmp`, `Pkm`, `Ktx`, `Astc`, `Avif` to `ImageFormat` enum; updated `SkiaImageDecoder.SupportedExtensions` and format mappings) |
| **4.12** Format abstraction — `IImageDecoder` | Introduce a thin `IImageDecoder` interface in `WebPViewer.Core` so PNG/JPEG/GIF/SkiaSharp decoders slot in beside `IWebPDecoder` without modifying the pipeline. Register decoders by MIME type / extension via DI. Update `ImageFormat` enum to include new format values. | **Completed** (`IWebPDecoder` inherits `IImageDecoder`; `ImagePipeline` and `FormatConverter` route via `IEnumerable<IImageDecoder>`; DI registers decoders cleanly as `IImageDecoder` singletons) |
| **4.7** Final QA & bug fixes | Manual testing pass across Windows 10 and 11. | **Planned** |

#### Sprint 5 UI Redesign — Control Layout & Icon System (June 2026)

| Task | Details | Status |
|---|---|---|
| **5.1** Integrate `Material.Icons.WinUI3` NuGet | Add the `Material.Icons.WinUI3` package to `WebPViewer.WinUI`. Replace all current toolbar glyphs / emoji with `MaterialIcon` / `MaterialIconView` controls using the appropriate `MaterialIconKind` values. Establish a project-wide convention for icon sizing and theming. | **Completed** |
| **5.2** Bottom control bar — zoom controls | Move the zoom-related controls (Zoom In, Zoom Out, Fit, 1:1) from the top toolbar to a new dedicated control bar anchored to the bottom of the main window. The bar should be centered horizontally and visually distinct (e.g., floating pill / semi-transparent panel). | **Completed** (Top toolbar has been refactored into two independent regions. Left region holds Open File and Export controls. Right region holds Theme toggle. The center area remains clear for the custom title bar. Bottom region is now populated with zoom controls: zoom-out button, zoom-in button, Fit/1:1 toggle button, and current zoom level display.) |
| **5.3** Merge Fit / 1:1 toggle behavior | Fit / 1:1 Merged into one control button with toggle behavior. Default is Fit. | **Completed** (Replaced the two separate `AppBarToggleButton` controls with a single `ToggleButton` (`FitToggleButton`) inside the bottom zoom bar pill. `IsChecked=True` → Fit-to-window (default on image load); `IsChecked=False` → Actual Size (1:1). A third "indeterminate" visual state (null) is applied automatically during manual zoom interactions — the label and icon update to reflect the current zoom percentage and a Magnify icon. `SetFitToggleState(bool)` centralises all state changes. Window `SizeChanged` handler reapplies the fit calculation while in Fit mode.) |
| **5.4** Split top control bar | Reorganize the top `CommandBar` / toolbar into three independent areas. The **Top left region corner** contains: Open File, Export / Save As and Remove/Delete Controls. The **Top right corner region** contains the slideshow and Theme toggle controls. **The top center bar** contains Rotate, Flip, resize and crop controls. The **center bottom bar** contains zoom controls (Zoom In, Zoom Out, Fit/1:1 toggle button, and current zoom level display).  | **Completed** (The single flat `CommandBar` (Row 1) was replaced by a `Grid` with five columns hosting three independent `CommandBar` controls: **Left** — Open, Export, Delete (new); **Center** — animation frame controls (PrevFrame, Play/Pause, NextFrame) followed by edit controls (Rotate, Flip, Resize, Crop); **Right** — Slideshow, Theme toggle. Zoom controls were fully moved out of the top bar into a **centered floating pill** (`ZoomControlBar` `Border`) anchored to the bottom of the content area (Row 2), containing: Zoom Out button, zoom-level label, Zoom In button, a divider, and the new `FitToggleButton`. The pill is hidden until an image is loaded. An `AnimationSeparator` inside the center bar is shown/hidden alongside the animation controls so the layout stays clean for static images.) |
| **5.5** Next / Previous navigation as side icons | Replace the current **Previous** and **Next** toolbar buttons with icon-only controls positioned at the vertical center of the left and right edges of the window respectively. Icons to be determined once the `Material.Icons.WinUI3` icon set has been reviewed. For now the controls remain in their current location until final icon choices are made. | **Completed** (Moved Next/Previous buttons to Left and Right sides of the main viewer window as icon-only circular buttons, getting rid of labels and using ChevronLeft/ChevronRight material path icons. Controlled visibility to show them only when multiple files are indexed.) |
| **5.6** Animation controls in bottom control bar | When opening a Gif or Webp animation in the app, the controls for previous frame, play and next frame should be located at the center of the bottom control bar, and must be only icons. Add labels (tooltips) to these controls on mouse hover. | **Completed** (Previous frame, Play/Pause and Next frame are icon-only buttons in the center of `ZoomControlBar`, with tooltips; shown only for animated images) |
| **5.7** Auto-hide floating controls | The controls floating over the image disappear when the mouse stays still for 1-2 seconds and reappear when it moves over the canvas. | **Completed** (Bottom bar, frame slider and side arrows are grouped in `FloatingControls` and fade out after 1.5 s; they stay while the pointer is over one of them. The top toolbar is not affected) |
| **5.8** Crop rework | Make crop work on export and easy to understand. | **Completed** (`FormatConverter` crashed when exporting a crop because it used an image already disposed. New `CropOverlay` with handles and a shaded outside area, and a Reset / Cancel / Apply bar. The viewer shows the cropped result, also with rotate and flip) |

#### Sprint 5 (continued): Fixes & Phase 1 Closing

Added on December 27, 2026, after checking this plan against the code. Listed in the recommended order. File names are relative to `src/` unless they start with `tests/`.

| Task | Details | Done when | Status |
|---|---|---|---|
| **5.9** Export formats (was: Fix BMP export) | Decided on December 28: BMP export is removed instead of fixed. Images are exported only to JPG/JPEG, PNG, WebP and AVIF; BMP files can still be opened. Skia encodes the first three. It has no AVIF encoder, so `AvifEncoder` uses `Magick.NET-Q8-x64` (Apache 2.0, adds about 25 MB, loaded only when exporting AVIF, x64 only). Every export is written to a temporary file that replaces the target only on success. Animated images export their first frame, and exporting over the animation itself is refused. | A failed export leaves the existing file intact; tests cover the four formats with real pixels. | **Implemented on December 28; pending a test on Windows** |
| **5.10** Apply EXIF orientation | `SKCodec` reports the orientation (`EncodedOrigin`) but does not apply it. In `WebPViewer.Core/Decoding/SkiaImageDecoder.cs`, swap width/height in `LoadMetadata` when needed and rotate/mirror in `DecodeFrame` and `DecodeFrameInto`. Use the extra buffer only for images that need it, to keep the 4K memory gains. | A phone photo taken in portrait shows upright and exports upright, and crop matches; a test covers the 8 orientations. | **Implemented on December 28; pending a test on Windows** (`ExifOrientation.cs`; tests cover the 8 orientations, export and crop. EXIF orientation inside `.webp` files is still ignored) |
| **5.11** Slideshow and delete keep the wrong position | (a) The slideshow moves `_currentDirectoryIndex` but the viewer keeps the old image, so after leaving it, Delete removes the wrong entry from the list (the file sent to the Recycle Bin is the right one) and the arrows jump. Load the last slide in the viewer on exit, and look up the deleted file by path. (b) Each slide is decoded twice: `UpdateSlideshowDisplay` loads it again after `LoadSlideshowFrameAsync`. (c) Preload the next slide. All in `WebPViewer.WinUI/Views/MainWindow.xaml.cs`. | Leaving the slideshow shows the last slide; Delete then goes to the right neighbour; each slide is decoded once. | **Implemented on December 28; pending a test on Windows** (`ShowSlideAsync` in `MainWindow.xaml.cs`. Open, Export and Delete shortcuts do nothing during the slideshow) |
| **5.12** Reliable settings | `MainWindow_Closed` is `async void` and awaits `SaveAsync`, so the process can end before the file is written. Add a synchronous save to `JsonSettingsStore` (temporary file + move). Save the window position too, and do not save the size while in fullscreen. Recent files are stored but never shown: add a menu to the Open button. | Size, position and theme survive 10 quick close/open cycles; recent files can be opened from the menu. | **Implemented on December 28; pending a test on Windows** (`ISettingsStore.Save` replaces `SaveAsync`. The maximized state is saved too. Recent files are in a button next to Open) |
| **5.13** ESC leaves fullscreen | In `RootGrid_KeyDown` (`MainWindow.xaml.cs`), when neither slideshow nor crop is active and the window is fullscreen, call `ToggleFullScreen()`. | F11 then ESC returns to the normal window. | **Implemented on December 28; pending a test on Windows** |
| **5.14** One list of supported formats | The app offers TIFF but can never open it. The extension list is repeated in `MainWindow.xaml.cs` (twice), `App.xaml.cs` and `ImageViewerViewModel.cs`. Remove from `SkiaImageDecoder` the formats Skia cannot decode (TIFF, and AVIF, which moves to its own decoder in 5.18; check WBMP, PKM, KTX, ASTC with a real file) and use `IImagePipeline.GetSupportedExtensions()` everywhere. | Every format offered in the dialog opens, by dialog, drag-and-drop and command line. | **Implemented on January 2; pending a test on Windows** (checked with real files: Skia opens WBMP but not TIFF, PKM, KTX or ASTC, so those four were removed. The dialogs, drag-and-drop, command line and folder list all use `GetSupportedExtensions()`; a test opens a real file of every offered format) |
| **5.15** Faster folder indexing and cold start | `IndexDirectory` lists and sorts the folder on the UI thread on every image change: move it to the background and repeat it only when the folder changes. Then measure cold start on the Windows PC in Release **before** changing anything (goal: < 100 ms). Candidates: ReadyToRun, a single window resize (today the constructor sets 1280×800 and `RestoreSettings` resizes again), cost of the Material icons. | Browsing a folder with thousands of images does not freeze; before/after startup times are written here. | **Partial** — folder indexing implemented on January 2, pending a test on Windows (`FolderIndex.cs` lists in the background, and only when it is another folder or its modification time changed; the arrows appear when the list is ready). Cold start not started: it has to be measured on the Windows PC first |
| **5.16** "Open with" and installer | Build as MSIX (`WindowsPackageType`), add the missing logos to `WebPViewer.WinUI/Assets`, declare every supported format in `Package.appxmanifest`, and sign with a development certificate. A packaged app receives the file through `AppInstance.GetCurrent().GetActivatedEventArgs()`, so `App.HandleFileActivation` must read it there as well as from the arguments. Drop `win-arm64` or add its `libwebp` binaries: only `win-x64` ones are bundled, so WebP would fail on ARM64. | Installed on a clean PC, "Open with…" opens a `.webp` and a `.jpg`. | **Planned** |
| **5.17** ViewModel tests (closes 2.6) | Cover `ImageViewerViewModel` (load, frames, zoom, rotate/flip, reset on new image) and `SlideshowViewModel` (next/prev wrap-around, empty list) in `tests/WebPViewer.Shared.Tests`. Make the `ExportViewModel` test that uses `C:\` paths portable, so it also passes on Linux in Phase 2. | `dotnet test` passes on Windows. | **Planned** |
| **5.18** View AVIF images | Requested on December 28. Do it right after 5.14. The app exports AVIF but cannot open it, because the bundled Skia has no AVIF decoder. Add an `AvifImageDecoder` (`IImageDecoder`, `IDirectFrameDecoder`) in `WebPViewer.Core/Decoding` using `Magick.NET`, already included for export, and register it in `ServiceCollectionExtensions`. Read only the header in `LoadMetadata`, and load the library only when an AVIF is opened, so startup is not affected. Check rotated photos and transparency. Animated AVIF: show the first frame; playback is out of scope for now. Speed measured on Linux with a 10-megapixel photo: about 0.6 s per image, 1.3 s for the first one, against 0.06 s for the same photo in JPEG. | `.avif` files open by dialog, drag-and-drop, command line, arrows and slideshow; an AVIF exported by the app opens again and can be exported to the other formats; tests cover size, pixels and transparency. | **Implemented on January 2; pending a test on Windows** (`AvifImageDecoder.cs`. Tests cover size, pixels, transparency, rotated and mirrored files, animated files and export to the four formats. x64 only, like AVIF export) |

After these tasks, close Phase 1 with the manual pass on Windows 10 and 11 (**4.7**).

#### Phase 1 Total: ~7–8 weeks (1 developer)

---

### Phase 2 — Cross-Platform via Avalonia (timeline TBD)

#### Sprint 6: Avalonia Project Setup (Weeks 1–2)

| Task | Details | Status |
|---|---|---|
| **6.1** Create `WebPViewer.Avalonia` project | Reference `Shared` and `Core`. Configure Avalonia 11+ templates. | **Completed** (Avalonia UI project scaffolded & linked; it uses Avalonia 12.0.3) |
| **6.2** `MainWindow.axaml` | Recreate main layout in Avalonia XAML. Use Avalonia's theming (FluentTheme). | **Scaffolded** (Placeholder layout only) |
| **6.3** `ImageViewerView.axaml` | Port image display. Use Avalonia's `Image` control or `SKCanvasView` (SkiaSharp). | **Scaffolded** (Shows a "Coming in Phase 2" text; no image display yet) |
| **6.4** Platform services | Implement `IFileDialogService`, `INavigationService` for Avalonia. | **Scaffolded** (`AvaloniaFileDialogService` methods throw `NotImplementedException`) |
| **6.5** DI wiring | Same `AddWebPViewerCore()` + `AddWebPViewerShared()`, plus Avalonia-specific services. | **Completed** (`App.axaml.cs` registers Core, Shared and the Avalonia services) |

#### Sprint 7: Platform Integration & Packaging (Weeks 3–5)

| Task | Details | Status |
|---|---|---|
| **7.1** libwebp multi-RID | Bundle `libwebp` for `linux-x64`, `osx-x64`, `osx-arm64` via NuGet runtime packages. | **Planned** |
| **7.2** Linux shell integration | `.desktop` file + MIME type registration via `xdg-mime`. Package as `.deb` or Flatpak. | **Planned** |
| **7.3** macOS shell integration | `Info.plist` with `CFBundleDocumentTypes`. Package as `.app` bundle / `.dmg`. | **Planned** |
| **7.4** CI/CD setup | GitHub Actions matrix: `win-x64`, `linux-x64`, `osx-x64`, `osx-arm64`. Build, test, package. | **Planned** |
| **7.5** Testing & polish | Functional testing on Ubuntu 22.04+, macOS 13+, Windows 10/11. | **Planned** |

#### Phase 2 Total: ~5–9 weeks (1 developer)

---

## 7. Summary

```
┌─────────────────────────────────────────────────────────────────┐
│                     PHASE 1 (Weeks 1–8)                         │
│                                                                 │
│  Sprint 1 ──── Sprint 2 ──── Sprint 3 ──── Sprint 4            │
│  Core lib      ViewModels    WinUI views   Polish & v1.0       │
│  libwebp       Abstractions  Shell integ.  Editing, slideshow  │
│  Tests         DI            Theme         Settings, QA        │
│                                                                 │
│  Deliverable: Windows-only WebP Viewer (WinUI 3 / MSIX)         │
├─────────────────────────────────────────────────────────────────┤
│                     PHASE 2 (timeline TBD)                      │
│                                                                 │
│  Sprint 6 ──────────── Sprint 7                                 │
│  Avalonia views        Multi-RID, shell, CI/CD, testing         │
│  Platform services     Linux/macOS packaging                    │
│                                                                 │
│  Deliverable: Cross-platform WebP Viewer (Avalonia 11+)         │
└─────────────────────────────────────────────────────────────────┘
```

### What's Locked

- **Language**: C# 12 / .NET 8
- **Phase 1 UI**: WinUI 3
- **Phase 2 UI**: Avalonia 11+
- **Layer separation**: Enforced from day one via `Directory.Build.props`
- **Shell integration (Phase 1)**: "Open with…" only (MSIX manifest)
- **CI/CD**: Deferred to Phase 2

### Current Progress Summary

The foundational layers and shared architectures are already successfully built and compile cleanly:
*   **Layer Separation Enforced**: The solution-wide rules in `Directory.Build.props` are active, ensuring `Core` and `Shared` projects have zero UI framework references.
*   **Infrastructure & Cache Complete**: The thread-safe, concurrent LRU `FrameCache`, `ImagePipeline`, and JSON-based `JsonSettingsStore` are fully implemented.
*   **Native WebP Loading Verified**: Native `libwebp`, `libwebpdemux`, and `libsharpyuv` binaries are bundled. The `WebPViewer.Sandbox` interactive console app successfully tests and validates native DLL binding, raw P/Invoke execution, and memory allocation controls.
*   **Framework-Agnostic ViewModels**: State machines and command logic for key UI flows—including main navigation, zooming/panning, slideshow pacing, and export configurations—are fully implemented in the `Shared` layer using `CommunityToolkit.Mvvm`.

### Next Actions

Updated on January 2, 2027.

1.  **Now**: test tasks 5.9 to 5.14, 5.18 and the folder part of 5.15 on Windows. They are implemented, but the WinUI part has not been confirmed there yet. Measure the cold start in Release too (5.15).
2.  **Next session**: 5.15 (cold start, once measured), 5.16 ("Open with" and installer), 5.17 (ViewModel tests), and the final QA (4.7).
3.  **Phase 2** (Avalonia, Sprints 6 and 7) starts once Phase 1 is closed.

---

## 8. Development Status (As of May 2026)

### 8.1 Completed Components

*   **Solution Structure (`WebPViewer.sln`)**: Multi-project scaffolding containing Core services, Shared models/ViewModels, WinUI 3 and Avalonia 11 UI heads, Sandbox console app, and test assemblies.
*   **Dependency Protection (`Directory.Build.props`)**: Build-time rules preventing UI framework imports inside lower layer class libraries.
*   **Native Interop Signature Layer (`NativeInterop.cs`)**: Complete P/Invoke definitions for basic WebP metadata retrieval, raw BGRA static frame decode, and Demuxer animation controls. **Key finding**: the bundled `libwebpdemux.dll` exports `WebPAnimDecoderNewInternal` (version-tagged ABI guard) rather than the plain `WebPAnimDecoderNew` macro — the interop layer now calls the internal entry point directly, passing `WEBP_DEMUX_ABI_VERSION = 0x0107`.
*   **Native Run-Times (`win-x64`)**: Dynamic link libraries (`libwebp.dll`, `libwebpdemux.dll`, `libsharpyuv.dll`) placed inside the Core project runtime directories, automatically deploying to build targets.
*   **LRU Memory Cache (`FrameCache.cs`)**: Thread-safe frame caching using `ConcurrentDictionary` and `LinkedList` to track and purge least recently used frames.
*   **Image Pipeline Coordinator (`ImagePipeline.cs`)**: Coordinates file system read operations, frame-level native decodes, and LRU cache mappings.
*   **Shared Application Layer (`WebPViewer.Shared`)**: Framework-independent ViewModels implementing viewing, playing, pausing, sizing controls (`ImageViewerViewModel`), target selection and paths (`ExportViewModel`), and folder navigation/intervals (`SlideshowViewModel`).
*   **JSON Configuration Engine (`JsonSettingsStore.cs`)**: Thread-safe background writing/loading of arbitrary application configurations (theme preferences, size thresholds, etc.) using `System.Text.Json`.
*   **Testing Harness (`WebPViewer.Sandbox`)**: Interactive console testing interface supporting raw DLL loads, basic P/Invoke evaluations, cache evictions, and pipeline smoke tests.

### 8.2 In-Progress / Scaffolded Components

*   **WebP Decoder (`WebPDecoder.cs`)**: **Fully implemented and tested.** Static and animated decode paths complete. `IsStaticWebP` RIFF header inspection avoids the animation decoder for static images, preserving the fast `WebPDecodeBGRA` path. 35 xUnit tests cover all three public methods, positive and negative paths, pixel accuracy (lossless round-trip), frame duration fidelity, and error propagation.
*   **Format Exporter (`FormatConverter.cs`)**: **Fully implemented and tested.** Uses SkiaSharp to convert raw BGRA arrays into PNG, JPEG, and BMP files on disk.
*   **WinUI 3 Layouts (`WebPViewer.WinUI`)**: View windows and pages (`MainWindow`, `ImageViewerPage`, `ExportDialog`) created. Main image viewer, animation playback (with exact frame durations and autoplay), zoom controls, drag and drop, file dialogs, and the export dialog have been fully implemented.
*   **Avalonia 11 Layouts (`WebPViewer.Avalonia`)**: Corresponding cross-platform XAML views and program stubs set up.
*   **Unit Tests (`tests/*`)**: Test structures linked and active. 46 tests currently passing, covering `WebPDecoder` logic, `FormatConverter` integrations, `ExportViewModel` behaviors, and integration tests using sample `.webp` images.

### 8.3 New Requirements (Sprint 4 addition — June 2026)

*   **Multi-format viewer support requested**: The viewer must be extended beyond WebP to support opening and displaying images in additional formats. **Must-have**: PNG (`.png`), JPEG (`.jpg`/`.jpeg`), and animated GIF (`.gif`). **Nice-to-have**: all additional raster formats supported by the bundled SkiaSharp/Skia build (BMP, TIFF, ICO, AVIF, etc.), gated by a runtime capability check via `SKCodec.EncodedFormat`. A new `IImageDecoder` abstraction (task 4.12) will unify WebP and all other formats in the pipeline without breaking existing architecture.

### 8.4 Sprint 3–4 Progress Update (June 2026)

*   **Task 4.5 — Keyboard Shortcuts (Completed)**: Full keyboard shortcut set implemented in `MainWindow.xaml.cs`. **F11** toggles `AppWindowPresenterKind.FullScreen` for the main viewer window. **Space** triggers play/pause for animated images (WebP/GIF). **ESC** exits crop mode, slideshow, or fullscreen in priority order. **Ctrl+O** opens the file picker. **Ctrl+S / Ctrl+E** triggers the export dialog. Arrow keys (← →) navigate between images in the directory. Accelerators are declared in both XAML `<KeyboardAccelerator>` elements and C# code-behind.
*   **Task 4.6 — Settings Persistence (Completed)**: `RestoreSettings()` is called on first window activation; `MainWindow_Closed` persists window width, height, active theme, and a 10-entry recent-files MRU list to `settings.json` via `ISettingsStore`. `AddToRecentFiles()` maintains the list, deduplicating and capping at 10 entries.
*   **Task 4.8 — Multi-format viewer: PNG (Completed)**: `SkiaImageDecoder` class added to `WebPViewer.Core.Decoding`, implementing the new `IImageDecoder` interface. `ImagePipeline` routes `.png` files through the Skia path. File-open dialog, drag-and-drop, and `IndexDirectory` now accept all supported extensions. `FormatConverter` exports from any source format.
*   **Task 4.9 — Multi-format viewer: JPEG (Completed)**: `.jpg` / `.jpeg` files handled by `SkiaImageDecoder`. SkiaSharp applies EXIF auto-orientation automatically during `SKCodec` decode, satisfying the EXIF orientation requirement without additional code.
*   **Task 4.10 — Multi-format viewer: GIF (Completed)**: `SkiaImageDecoder.LoadMetadata` extracts frame count and per-frame durations from `SKCodec.FrameInfo`; `FrameDurationsMs` is stored on `WebPImage`. `DecodeFrame` composites GIF frames respecting GIF disposal methods. The existing `DispatcherTimer` animation loop in `MainWindow` is reused unchanged.
*   **Task 4.11 — Multi-format viewer: additional SkiaSharp formats (Completed)**: Added support for formats natively decoded by SkiaSharp (`BMP`, `TIFF`, `ICO`, `WBMP`, `PKM`, `KTX`, `ASTC`, `AVIF`). These formats are now included in the `ImageFormat` enum and mapped by `SkiaImageDecoder`.
*   **Task 4.12 — Format abstraction (Completed)**: `IWebPDecoder` was modified to inherit from `IImageDecoder`. `ImagePipeline` and `FormatConverter` now use a generic `IEnumerable<IImageDecoder>` injection, dynamically routing files based on the file extension match within `SupportedExtensions`. Decoders are cleanly registered as `IImageDecoder` singletons in DI.

### 8.5 UI Redesign Decisions (June 2026)

The following layout and interaction decisions were made after reviewing the current WinUI interface and will drive tasks 4.13–4.18:

*   **Icon Library**: Adopt `Material.Icons.WinUI3` NuGet package as the single source of truth for all UI icons. All existing emoji/glyph-based icons will be replaced with `MaterialIconKind` values for consistency and scalability (task 4.13).
*   **Bottom Control Bar**: Zoom-related controls (Zoom In, Zoom Out, Fit, 1:1) will be moved from the top toolbar to a centered, visually distinct control bar at the bottom of the window (task 4.14).
*   **Fit / 1:1 Toggle**: The Fit and 1:1 zoom modes will behave as a mutually exclusive toggle. Fit is the default on image load; the active mode is visually distinguished. (task 4.15).
*   **Split Top Bar — Left**: File operation controls (Open, Export/Save As) will be isolated to the top-left corner of the window (task 4.16).
*   **Split Top Bar — Right**: The theme toggle will be isolated to the top-right corner, keeping the title-bar drag region unobstructed (task 4.17).
*   **Side Navigation Icons**: Next (right edge) and Previous (left edge) navigation will be presented as vertically centered icon controls flanking the image area, replacing the current toolbar buttons. Final icon selection is deferred until the Material icon set has been reviewed (task 4.18).

### 8.6 Sprint 5 Progress Update (June 2026)

*   **Task 5.1 — Material.Icons.WinUI3 Integration (Completed)**: The `Material.Icons.WinUI3` NuGet package (v3.0.2) is referenced in `WebPViewer.WinUI.csproj`. A project-wide icon convention is established: all `AppBarButton.Icon` slots use the new `MaterialPathIcon` class (`Converters/MaterialPathIcon.cs`), which subclasses `PathIcon` (a proper `IconElement` derivative) and exposes a `Kind` dependency property mapped to `MaterialIconKind`. This design was necessary because `MaterialIcon` (the control provided by the package) extends `Control`, not `IconElement`, causing XAML compiler error **WMC0015** when placed directly in `AppBarButton.Icon`. The `MaterialPathIcon` resolves the SVG geometry at construction time via `MaterialIconDataProvider.Get<Geometry>()` after ensuring the geometry parser is initialised once via `MaterialIconParser.Parse`. Runtime icon swaps (Play/Pause button, Theme button) use the `MaterialPathIcon.Create(MaterialIconKind)` factory method. Decorative standalone icons in the drop-hint panel and title bar continue to use `MaterialIcon` (a `Control`) without restriction. The full solution builds with **0 errors** under x64 Debug.
*   **Task 5.5 — Next / Previous navigation as side icons (Completed)**: The Next and Previous toolbar buttons have been replaced with icon-only circular buttons positioned at the vertical center of the left and right edges of the main window. The buttons use `ChevronLeft` and `ChevronRight` icons from the `Material.Icons.WinUI3` library via the `MaterialPathIcon` converter class, removing text labels for a cleaner interface. In `MainWindow.xaml.cs`, `UpdateDirectoryNavButtons` is updated to show these buttons (`Visibility.Visible`) only when multiple images are indexed in the active folder, hiding them to prevent clutter when viewing a single image.
*   **Task 5.6 — Animation controls in bottom control bar (Completed)**: Previous frame, Play/Pause and Next frame are icon-only buttons in the center of `ZoomControlBar`, with tooltips; shown only for animated images.
*   **Task 5.3 — Fit / 1:1 Toggle Behavior (Completed)**: Converted the Fit and 1:1 buttons to `AppBarToggleButton` in `MainWindow.xaml`. Implemented mutual exclusion logic in `MainWindow.xaml.cs` click handlers so selecting one automatically unchecks the other. Manual zooming (via Zoom In, Zoom Out, trackpad pinch, or mouse wheel) automatically unchecks both toggles and sets the ViewModel's `FitMode` to `Manual`. Default state on image load sets `FitButton.IsChecked = true` and `ActualSizeButton.IsChecked = false`, applying the fit-to-window layout calculations immediately. Added a window `SizeChanged` event handler that dynamically recalculates and applies the fit zoom factor to the ScrollViewer when window resizing occurs while "Fit" mode is active.
*   **Task 5.4 — Split Top Control Bar (Completed)**: The single flat `CommandBar` was replaced with a `Grid` (5-column layout) hosting three independent `CommandBar` regions in Row 1 of the root `Grid`. **Left region**: Open, Export, and a new **Delete** button (sends current image to the Recycle Bin via `StorageFile.DeleteAsync(StorageDeleteOption.Default)`, confirms via `ContentDialog`, then auto-navigates to the next image). **Center region**: Animation controls (PrevFrame, Play/Pause, NextFrame — with an `AnimationSeparator` that is shown only for animated files) followed by editing controls (Rotate, Flip, Resize, Crop). **Right region**: Slideshow and Theme toggle. The zoom controls were extracted from the toolbar entirely and placed in a centered floating pill `Border` (`ZoomControlBar`) anchored to the bottom of the content area, containing Zoom Out, a zoom-level `TextBlock`, Zoom In, a visual divider, and the new single `FitToggleButton`. The pill is `Visibility.Collapsed` until an image is loaded. The `FitToggleButton` (`ToggleButton`, not `AppBarToggleButton`) unifies the 5.3 Fit/1:1 behavior: `IsChecked=True` → Fit, `IsChecked=False` → 1:1, `IsChecked=null` (indeterminate) → Manual zoom with live percentage feedback in its label.

### 8.7 Progress Update (December 2026)

*   **Animation playback (December 18)**: frames are decoded one at a time in the background (`AnimationFrameReader`, `IAnimationSession`) instead of all in memory. WebP animations use their real frame durations, and the red/blue swap is fixed. Tested on Windows.
*   **Static 4K images (December 18)**: pixels are decoded straight into the bitmap shown on screen, with no intermediate copy and no cache entry. Tested on Windows.
*   **Controls and crop (December 27)**: tasks 5.6, 5.7 and 5.8. Tested on Windows.
*   **Plan review (December 27)**: statuses compared with the code. Tasks 3.6, 4.3, 4.5, 4.6, 4.9 and 4.11 went from Completed to Partial. The BMP export failure, the missing EXIF rotation and the TIFF/AVIF failures were reproduced by running `WebPViewer.Core` on Linux with the same SkiaSharp version (3.119.4); the rest comes from reading the code. The resulting work is in tasks 5.9–5.17. Earlier notes in section 8 are kept as history and may be out of date.
*   **Export formats and fixes (December 28)**: tasks 5.9 to 5.13. `Core` and `Shared` were built and tested on Linux, and the WinUI C# code was compiled against the Windows App SDK; the XAML and the app itself still have to be tested on Windows. Notes above that mention BMP export are history.
*   **Formats, AVIF and large folders (January 2, 2027)**: tasks 5.14, 5.18 and the folder part of 5.15. `Core` and `Shared` were built and tested on Linux, and the WinUI C# code was compiled against the Windows App SDK; the XAML and the app itself still have to be tested on Windows.
