using System.Diagnostics;
using System.Runtime.InteropServices;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;

namespace WebPViewer.Sandbox;

/// <summary>
/// Interactive console sandbox for live-testing WebPViewer.Core functionality.
/// Provides menu-driven access to decoding, metadata, and pipeline operations.
/// </summary>
internal static class Program
{
    private static readonly WebPDecoder _decoder = new();

    static async Task Main(string[] args)
    {
        Console.Title = "WebPViewer Sandbox";
        PrintBanner();

        string? defaultPath = args.Length > 0 ? args[0] : @"c:\git\ProjectWinP\tests\Samples\gif_sample.gif";
        await TestImagePipeline(defaultPath);
        return;

        while (true)
        {
            PrintMenu();
            var key = Console.ReadKey(intercept: true).Key;
            Console.WriteLine();

            try
            {
                switch (key)
                {
                    case ConsoleKey.D1:
                    case ConsoleKey.NumPad1:
                        TestNativeLibraryLoading();
                        break;

                    case ConsoleKey.D2:
                    case ConsoleKey.NumPad2:
                        TestGetInfo(ref defaultPath);
                        break;

                    case ConsoleKey.D3:
                    case ConsoleKey.NumPad3:
                        TestDecodeBGRA(ref defaultPath);
                        break;

                    case ConsoleKey.D4:
                    case ConsoleKey.NumPad4:
                        TestLoadMetadata(ref defaultPath);
                        break;

                    case ConsoleKey.D5:
                    case ConsoleKey.NumPad5:
                        TestDecodeAllFrames(ref defaultPath);
                        break;

                    case ConsoleKey.D6:
                    case ConsoleKey.NumPad6:
                        TestFrameCache();
                        break;

                    case ConsoleKey.D7:
                    case ConsoleKey.NumPad7:
                    {
                        string pipelinePath = PromptFilePath(ref defaultPath);
                        await TestImagePipeline(pipelinePath);
                        break;
                    }

                    case ConsoleKey.D0:
                    case ConsoleKey.NumPad0:
                    case ConsoleKey.Escape:
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.WriteLine("Goodbye!");
                        Console.ResetColor();
                        return;

                    default:
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine("Invalid option. Press a number key.");
                        Console.ResetColor();
                        break;
                }
            }
            catch (NotImplementedException)
            {
                Console.ForegroundColor = ConsoleColor.DarkYellow;
                Console.WriteLine("  ⚠ Not yet implemented (TODO stub hit).");
                Console.ResetColor();
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  ✗ ERROR: {ex.GetType().Name}: {ex.Message}");
                if (ex.InnerException is not null)
                    Console.WriteLine($"    Inner: {ex.InnerException.Message}");
                Console.ResetColor();
            }

            Console.WriteLine();
        }
    }

    // ────────────────────────────────────────────────────────────────
    // Menu & UI helpers
    // ────────────────────────────────────────────────────────────────

    private static void PrintBanner()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("""
        ╔══════════════════════════════════════════════╗
        ║        WebPViewer.Core — Sandbox Console     ║
        ║   Live-testing native interop & services     ║
        ╚══════════════════════════════════════════════╝
        """);
        Console.ResetColor();

        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine($"  Runtime: {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"  OS:      {RuntimeInformation.OSDescription}");
        Console.WriteLine($"  Arch:    {RuntimeInformation.OSArchitecture}");
        Console.WriteLine($"  PID:     {Environment.ProcessId}");
        Console.ResetColor();
        Console.WriteLine();
    }

    private static void PrintMenu()
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("──── Select a test ────────────────────────────");
        Console.ResetColor();
        Console.WriteLine("  [1] Verify native library loading (libwebp + libwebpdemux)");
        Console.WriteLine("  [2] WebPGetInfo — read image dimensions");
        Console.WriteLine("  [3] WebPDecodeBGRA — decode static frame");
        Console.WriteLine("  [4] WebPDecoder.LoadMetadata — full metadata");
        Console.WriteLine("  [5] WebPDecoder.DecodeAllFrames — animated frames");
        Console.WriteLine("  [6] FrameCache — LRU cache smoke test");
        Console.WriteLine("  [7] ImagePipeline — end-to-end pipeline");
        Console.WriteLine("  [0] Exit");
        Console.Write("  > ");
    }

    private static string PromptFilePath(ref string? defaultPath)
    {
        if (defaultPath is not null)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"  Default: {defaultPath}");
            Console.ResetColor();
        }

        Console.Write("  Enter .webp file path (or press Enter for default): ");
        var input = Console.ReadLine()?.Trim().Trim('"');

        if (string.IsNullOrWhiteSpace(input))
        {
            if (defaultPath is null)
                throw new InvalidOperationException("No file path provided and no default set.");
            return defaultPath;
        }

        defaultPath = input;
        return input;
    }

    private static void PrintSuccess(string message)
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  ✓ {message}");
        Console.ResetColor();
    }

    private static void PrintInfo(string label, object? value)
    {
        Console.ForegroundColor = ConsoleColor.White;
        Console.Write($"    {label}: ");
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine(value);
        Console.ResetColor();
    }

    // ────────────────────────────────────────────────────────────────
    // Test implementations
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Test 1: Verify that native DLLs can be loaded via P/Invoke.
    /// Calls WebPGetDecoderVersion from libwebp and a demux function to confirm both libraries resolve.
    /// </summary>
    private static void TestNativeLibraryLoading()
    {
        Console.WriteLine("  Loading native libraries...");

        // Attempt to load libwebp
        var sw = Stopwatch.StartNew();
        bool webpLoaded = NativeLibrary.TryLoad("libwebp", typeof(Program).Assembly, null, out var webpHandle);
        sw.Stop();

        if (webpLoaded)
            PrintSuccess($"libwebp loaded ({sw.ElapsedMilliseconds}ms) — handle: 0x{webpHandle:X}");
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  ✗ libwebp FAILED to load.");
            Console.ResetColor();
        }

        // Attempt to load libwebpdemux
        sw.Restart();
        bool demuxLoaded = NativeLibrary.TryLoad("libwebpdemux", typeof(Program).Assembly, null, out var demuxHandle);
        sw.Stop();

        if (demuxLoaded)
            PrintSuccess($"libwebpdemux loaded ({sw.ElapsedMilliseconds}ms) — handle: 0x{demuxHandle:X}");
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  ✗ libwebpdemux FAILED to load.");
            Console.ResetColor();
        }

        // Attempt to load libsharpyuv (dependency)
        sw.Restart();
        bool sharpyuvLoaded = NativeLibrary.TryLoad("libsharpyuv", typeof(Program).Assembly, null, out var sharpyuvHandle);
        sw.Stop();

        if (sharpyuvLoaded)
            PrintSuccess($"libsharpyuv loaded ({sw.ElapsedMilliseconds}ms) — handle: 0x{sharpyuvHandle:X}");
        else
        {
            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine("  ⚠ libsharpyuv not loaded (may be statically linked or optional).");
            Console.ResetColor();
        }

        // Try calling WebPGetDecoderVersion if libwebp loaded
        if (webpLoaded)
        {
            try
            {
                var versionPtr = NativeLibrary.GetExport(webpHandle, "WebPGetDecoderVersion");
                var getVersion = Marshal.GetDelegateForFunctionPointer<Func<int>>(versionPtr);
                int version = getVersion();
                int major = (version >> 16) & 0xFF;
                int minor = (version >> 8) & 0xFF;
                int revision = version & 0xFF;
                PrintInfo("libwebp version", $"{major}.{minor}.{revision} (0x{version:X6})");
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.DarkYellow;
                Console.WriteLine($"  ⚠ Could not call WebPGetDecoderVersion: {ex.Message}");
                Console.ResetColor();
            }
        }
    }

    /// <summary>
    /// Test 2: Read image dimensions using the raw P/Invoke WebPGetInfo.
    /// </summary>
    private static void TestGetInfo(ref string? defaultPath)
    {
        string path = PromptFilePath(ref defaultPath);
        byte[] data = File.ReadAllBytes(path);

        Console.WriteLine($"  File size: {data.Length:N0} bytes");

        // Use reflection to call internal NativeInterop.WebPGetInfo
        // since NativeInterop is internal — this is intentional for sandbox exploration
        var nativeType = typeof(WebPDecoder).Assembly
            .GetType("WebPViewer.Core.Decoding.NativeInterop")!;

        var getInfoMethod = nativeType.GetMethod("WebPGetInfo",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

        var parameters = new object[] { data, (nuint)data.Length, 0, 0 };
        var result = (int)getInfoMethod.Invoke(null, parameters)!;
        int width = (int)parameters[2];
        int height = (int)parameters[3];

        if (result != 0)
        {
            PrintSuccess("WebPGetInfo succeeded");
            PrintInfo("Width", $"{width}px");
            PrintInfo("Height", $"{height}px");
            PrintInfo("Pixels", $"{(long)width * height:N0}");
            PrintInfo("Expected BGRA buffer", $"{(long)width * height * 4:N0} bytes");
        }
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  ✗ WebPGetInfo returned 0 — invalid WebP data?");
            Console.ResetColor();
        }
    }

    /// <summary>
    /// Test 3: Decode a static WebP frame to BGRA pixels.
    /// </summary>
    private static void TestDecodeBGRA(ref string? defaultPath)
    {
        string path = PromptFilePath(ref defaultPath);
        byte[] data = File.ReadAllBytes(path);

        Console.WriteLine($"  File size: {data.Length:N0} bytes");

        var nativeType = typeof(WebPDecoder).Assembly
            .GetType("WebPViewer.Core.Decoding.NativeInterop")!;

        // Decode BGRA
        var sw = Stopwatch.StartNew();
        var decodeBgraMethod = nativeType.GetMethod("WebPDecodeBGRA",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

        var parameters = new object[] { data, (nuint)data.Length, 0, 0 };
        var ptr = (IntPtr)decodeBgraMethod.Invoke(null, parameters)!;
        sw.Stop();

        int width = (int)parameters[2];
        int height = (int)parameters[3];

        if (ptr != IntPtr.Zero)
        {
            long bufferSize = (long)width * height * 4;
            PrintSuccess($"WebPDecodeBGRA succeeded in {sw.ElapsedMilliseconds}ms");
            PrintInfo("Dimensions", $"{width} × {height}");
            PrintInfo("Buffer ptr", $"0x{ptr:X}");
            PrintInfo("Buffer size", $"{bufferSize:N0} bytes ({bufferSize / 1024.0 / 1024.0:F2} MB)");

            // Sample first 4 pixels (BGRA)
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write("    First 4 pixels (BGRA): ");
            for (int i = 0; i < Math.Min(4, width * height); i++)
            {
                byte b = Marshal.ReadByte(ptr, i * 4 + 0);
                byte g = Marshal.ReadByte(ptr, i * 4 + 1);
                byte r = Marshal.ReadByte(ptr, i * 4 + 2);
                byte a = Marshal.ReadByte(ptr, i * 4 + 3);
                Console.Write($"[{r},{g},{b},{a}] ");
            }
            Console.WriteLine();
            Console.ResetColor();

            // Free the buffer
            var freeMethod = nativeType.GetMethod("WebPFree",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            freeMethod.Invoke(null, [ptr]);
            PrintSuccess("WebPFree called — buffer released");
        }
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  ✗ WebPDecodeBGRA returned null — decode failed.");
            Console.ResetColor();
        }
    }

    /// <summary>
    /// Test 4: Use the public WebPDecoder.LoadMetadata API.
    /// </summary>
    private static void TestLoadMetadata(ref string? defaultPath)
    {
        string path = PromptFilePath(ref defaultPath);

        Console.WriteLine($"  Loading metadata from: {Path.GetFileName(path)}");

        var sw = Stopwatch.StartNew();
        using var fs = File.OpenRead(path);
        var image = _decoder.LoadMetadata(fs);
        sw.Stop();

        PrintSuccess($"LoadMetadata completed in {sw.ElapsedMilliseconds}ms");
        PrintInfo("FilePath", image.FilePath);
        PrintInfo("Dimensions", $"{image.Width} × {image.Height}");
        PrintInfo("IsAnimated", image.IsAnimated);
        PrintInfo("FrameCount", image.FrameCount);
        PrintInfo("LoopCount", image.LoopCount);
        PrintInfo("TotalDurationMs", $"{image.TotalDurationMs}ms");
        PrintInfo("FileSizeBytes", $"{image.FileSizeBytes:N0}");
    }

    /// <summary>
    /// Test 5: Decode all animation frames using the public API.
    /// </summary>
    private static void TestDecodeAllFrames(ref string? defaultPath)
    {
        string path = PromptFilePath(ref defaultPath);

        Console.WriteLine($"  Decoding all frames from: {Path.GetFileName(path)}");

        var sw = Stopwatch.StartNew();
        using var fs = File.OpenRead(path);
        var frames = _decoder.DecodeAllFrames(fs);
        sw.Stop();

        PrintSuccess($"DecodeAllFrames completed in {sw.ElapsedMilliseconds}ms");
        PrintInfo("Frame count", frames.Count);

        long totalPixelBytes = 0;
        foreach (var frame in frames)
        {
            totalPixelBytes += frame.PixelData.Length;
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"    Frame #{frame.Index}: {frame.Width}×{frame.Height}, " +
                              $"duration={frame.DurationMs}ms, timestamp={frame.TimestampMs}ms, " +
                              $"data={frame.PixelData.Length:N0} bytes");
            Console.ResetColor();
        }

        PrintInfo("Total pixel data", $"{totalPixelBytes:N0} bytes ({totalPixelBytes / 1024.0 / 1024.0:F2} MB)");
    }

    /// <summary>
    /// Test 6: Smoke-test the FrameCache LRU implementation.
    /// </summary>
    private static void TestFrameCache()
    {
        Console.WriteLine("  Running FrameCache smoke tests...");

        using var cache = new FrameCache(maxFrames: 3);

        // Add items
        cache.Set("file1:0", new byte[100]);
        cache.Set("file1:1", new byte[200]);
        cache.Set("file1:2", new byte[300]);
        PrintSuccess($"Added 3 items. Count = {cache.Count}");

        // Verify retrieval
        bool found = cache.TryGet("file1:1", out var data);
        PrintSuccess($"TryGet('file1:1') = {found}, length = {data?.Length}");

        // Trigger eviction
        cache.Set("file2:0", new byte[400]);
        PrintSuccess($"Added 4th item. Count = {cache.Count} (should be 3)");

        // file1:0 should have been evicted (it was LRU)
        bool evicted = !cache.TryGet("file1:0", out _);
        if (evicted)
            PrintSuccess("file1:0 was evicted (correct LRU behavior)");
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  ✗ file1:0 was NOT evicted — LRU bug?");
            Console.ResetColor();
        }

        // Verify remaining items
        bool has1 = cache.TryGet("file1:1", out _);
        bool has2 = cache.TryGet("file1:2", out _);
        bool has3 = cache.TryGet("file2:0", out _);
        PrintInfo("Remaining", $"file1:1={has1}, file1:2={has2}, file2:0={has3}");

        // Clear
        cache.Clear();
        PrintSuccess($"Clear() called. Count = {cache.Count}");
    }

    /// <summary>
    /// Test 7: End-to-end ImagePipeline test.
    /// </summary>
    private static async Task TestImagePipeline(string path)
    {

        Console.WriteLine($"  Running ImagePipeline on: {Path.GetFileName(path)}");

        using var frameCache = new FrameCache();
        var pipeline = new WebPViewer.Core.Services.ImagePipeline(new IImageDecoder[] { _decoder, new SkiaImageDecoder() }, frameCache);

        // Load
        var sw = Stopwatch.StartNew();
        var image = await pipeline.LoadAsync(path);
        sw.Stop();

        PrintSuccess($"Pipeline.LoadAsync completed in {sw.ElapsedMilliseconds}ms");
        PrintInfo("Dimensions", $"{image.Width} × {image.Height}");
        PrintInfo("FrameCount", image.FrameCount);

        // Get first frame
        sw.Restart();
        var frame = await pipeline.GetFrameAsync(image, 0);
        sw.Stop();

        PrintSuccess($"Pipeline.GetFrameAsync(0) completed in {sw.ElapsedMilliseconds}ms");
        PrintInfo("Frame data", $"{frame.Length:N0} bytes");

        // Get first frame again (should be cached)
        sw.Restart();
        var frameCached = await pipeline.GetFrameAsync(image, 0);
        sw.Stop();

        PrintSuccess($"Pipeline.GetFrameAsync(0) [cached] completed in {sw.ElapsedMilliseconds}ms");
        PrintInfo("Same reference?", ReferenceEquals(frame, frameCached));

        for (int i = 1; i < image.FrameCount; i++)
        {
            sw.Restart();
            var f = await pipeline.GetFrameAsync(image, i);
            sw.Stop();
            PrintSuccess($"Pipeline.GetFrameAsync({i}) completed in {sw.ElapsedMilliseconds}ms");
        }
    }
}
