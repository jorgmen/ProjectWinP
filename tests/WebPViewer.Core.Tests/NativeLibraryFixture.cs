namespace WebPViewer.Core.Tests;

/// <summary>
/// Marker fixture for the "NativeLibrary" xUnit collection.
/// The actual DLL resolver is registered by <see cref="NativeLibraryInit"/>
/// via a <c>[ModuleInitializer]</c>, which fires before any test code runs.
/// This class exists solely so the <c>[CollectionDefinition]</c> attribute
/// compiles and the <c>[Collection("NativeLibrary")]</c> on test classes is valid.
/// </summary>
public sealed class NativeLibraryFixture : IDisposable
{
    public void Dispose() { }
}

[CollectionDefinition("NativeLibrary")]
public sealed class NativeLibraryCollection : ICollectionFixture<NativeLibraryFixture> { }
