using System.Buffers;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace WebPViewer.WinUI.Platform;

/// <summary>
/// Exposes the native pixel buffer of a <see cref="WriteableBitmap"/> as
/// <see cref="Memory{T}"/>, so Core decoders can write pixels straight into the
/// bitmap instead of into an intermediate managed array that is then copied.
/// </summary>
/// <remarks>
/// The pointer comes from the COM interface <c>IBufferByteAccess</c> and stays
/// valid for the lifetime of the bitmap, which this object keeps alive.
/// </remarks>
internal sealed unsafe class PixelBufferMemory : MemoryManager<byte>
{
    private static readonly Guid IID_IBufferByteAccess = new("905a0fef-bc53-11df-8c49-001e4fc686da");

    private readonly WriteableBitmap _owner;
    private readonly byte* _pointer;
    private readonly int _length;

    private PixelBufferMemory(WriteableBitmap owner)
    {
        _owner = owner;
        IBuffer buffer = owner.PixelBuffer;
        _length = (int)buffer.Capacity;
        _pointer = GetBufferPointer(buffer);
    }

    /// <summary>Returns a <see cref="Memory{T}"/> over <paramref name="bitmap"/>'s pixel buffer (BGRA8, premultiplied).</summary>
    public static Memory<byte> For(WriteableBitmap bitmap) => new PixelBufferMemory(bitmap).Memory;

    public override Span<byte> GetSpan() => new(_pointer, _length);

    public override MemoryHandle Pin(int elementIndex = 0) => new(_pointer + elementIndex, default, this);

    public override void Unpin() { }

    protected override void Dispose(bool disposing) => GC.KeepAlive(_owner);

    private static byte* GetBufferPointer(IBuffer buffer)
    {
        IntPtr unknown = WinRT.MarshalInterface<IBuffer>.FromManaged(buffer);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in IID_IBufferByteAccess, out IntPtr byteAccess));
            try
            {
                // IBufferByteAccess::Buffer(byte** value) is the first method after IUnknown (vtable slot 3).
                byte* data;
                var getBuffer = (delegate* unmanaged[Stdcall]<IntPtr, byte**, int>)(*(void***)byteAccess)[3];
                Marshal.ThrowExceptionForHR(getBuffer(byteAccess, &data));
                return data;
            }
            finally
            {
                Marshal.Release(byteAccess);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }
}
