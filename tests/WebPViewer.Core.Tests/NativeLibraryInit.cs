using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WebPViewer.Core.Tests;

/// <summary>
/// Module-level initializer that registers the native library resolver before
/// any test — or any other code in the assembly — touches a P/Invoke.
/// This is the only reliable hook that runs ahead of xUnit fixture constructors.
/// </summary>
internal static class NativeLibraryInit
{
    private static readonly string _nativeDir = Path.Combine(
        AppContext.BaseDirectory,
        "runtimes", "win-x64", "native");

    [ModuleInitializer]
    internal static void Initialize()
    {
        // Register for the test assembly (NativeEncoder lives here)
        NativeLibrary.SetDllImportResolver(
            typeof(NativeLibraryInit).Assembly,
            Resolve);

        // Register for the Core assembly so NativeInterop finds libwebpdemux
        NativeLibrary.SetDllImportResolver(
            typeof(WebPViewer.Core.Decoding.IWebPDecoder).Assembly,
            Resolve);
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        string candidate = Path.Combine(_nativeDir, libraryName + ".dll");
        if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out IntPtr handle))
            return handle;

        return IntPtr.Zero;
    }
}
