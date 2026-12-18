# WebPViewer.Sandbox

Interactive console application for live-testing **WebPViewer.Core** functionality — native library loading, P/Invoke decoding, and service-layer APIs.

## Quick Start

```powershell
# From the solution root
dotnet run --project src\WebPViewer.Sandbox

# Or with a default .webp file path
dotnet run --project src\WebPViewer.Sandbox -- "C:\path\to\image.webp"
```

## Prerequisites

| Requirement | Details |
|-------------|---------|
| .NET 8 SDK | `dotnet --version` ≥ 8.0 |
| Native DLLs | `libwebp.dll`, `libwebpdemux.dll`, `libsharpyuv.dll` — bundled automatically via `WebPViewer.Core` |
| Architecture | Windows x64 (native libs are compiled for `win-x64`) |

> [!NOTE]
> The native DLLs are copied to `runtimes/win-x64/native/` in the output directory automatically during build via the `WebPViewer.Core` project reference.

## Available Tests

The sandbox presents an interactive menu when launched:

| Key | Test | Requires File | Description |
|-----|------|:---:|-------------|
| `1` | Native library loading | No | Loads `libwebp`, `libwebpdemux`, and `libsharpyuv` via `NativeLibrary.TryLoad`. Calls `WebPGetDecoderVersion` to print the library version. |
| `2` | `WebPGetInfo` | Yes | Reads image width and height using the raw P/Invoke call (via reflection into internal `NativeInterop`). |
| `3` | `WebPDecodeBGRA` | Yes | Decodes a static WebP frame to a BGRA pixel buffer. Prints dimensions, buffer size, and samples the first 4 pixels. Frees the native buffer afterward. |
| `4` | `WebPDecoder.LoadMetadata` | Yes | Uses the public `IWebPDecoder.LoadMetadata` API to extract full image metadata (dimensions, frame count, animation info). |
| `5` | `WebPDecoder.DecodeAllFrames` | Yes | Uses the public `IWebPDecoder.DecodeAllFrames` API to decode all animation frames with timing info. |
| `6` | `FrameCache` smoke test | No | Exercises the LRU `FrameCache` — adds items, verifies retrieval, triggers eviction, and clears. No file needed. |
| `7` | `ImagePipeline` end-to-end | Yes | Runs the full pipeline: `LoadAsync` → `GetFrameAsync` → cached retrieval. Measures timing for each stage. |
| `0` | Exit | — | Quit the sandbox. |

## Usage Tips

- **File path memory**: Once you enter a `.webp` file path for any test, it becomes the default for subsequent tests. Just press `Enter` to reuse it.
- **Command-line default**: Pass a path as an argument to skip the first prompt:
  ```powershell
  dotnet run --project src\WebPViewer.Sandbox -- "samples\test.webp"
  ```
- **Start with test `1`**: Always run the native library loading test first to verify the DLLs are resolved correctly.
- **Test `6` needs no file**: The `FrameCache` test is self-contained and useful for verifying the LRU logic without any `.webp` files on hand.

## Implementation Status

Tests exercise both **implemented** and **stub** code in `WebPViewer.Core`:

| Test | Status |
|------|--------|
| `1` Native loading | ✅ Works now |
| `2` WebPGetInfo | ✅ Works now (raw P/Invoke) |
| `3` WebPDecodeBGRA | ✅ Works now (raw P/Invoke) |
| `4` LoadMetadata | ⚠️ Hits `NotImplementedException` (TODO in `WebPDecoder`) |
| `5` DecodeAllFrames | ⚠️ Hits `NotImplementedException` (TODO in `WebPDecoder`) |
| `6` FrameCache | ✅ Works now |
| `7` ImagePipeline | ⚠️ Hits `NotImplementedException` (depends on `WebPDecoder`) |

> [!TIP]
> As `WebPDecoder` methods are implemented, tests 4, 5, and 7 will start working automatically — no sandbox changes needed.

## Error Handling

The sandbox catches and displays errors gracefully:

- **`NotImplementedException`** → shown as `⚠ Not yet implemented (TODO stub hit)` in yellow.
- **All other exceptions** → shown as `✗ ERROR: TypeName: message` in red, with inner exception details if present.

## Project Structure

```
src/WebPViewer.Sandbox/
├── WebPViewer.Sandbox.csproj   # Console app, references WebPViewer.Core
├── Program.cs                  # Interactive menu + all test implementations
└── README.md                   # This file
```
