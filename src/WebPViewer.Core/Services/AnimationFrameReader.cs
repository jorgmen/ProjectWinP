using WebPViewer.Core.Decoding;

namespace WebPViewer.Core.Services;

/// <summary>
/// Plays an <see cref="IAnimationSession"/> with background decoding and a single
/// reusable frame buffer. Only one frame is ever held in managed memory, so an
/// animation costs <c>Width × Height × 4</c> bytes regardless of its frame count.
/// <para>
/// Usage (from the UI thread):
/// <list type="number">
///   <item><description>Call <see cref="PrefetchNext"/> to start decoding the next frame in the background.</description></item>
///   <item><description>On each timer tick call <see cref="TryTakeFrame"/>; when it returns <c>true</c>,
///   copy <see cref="FrameBuffer"/> to the screen and call <see cref="PrefetchNext"/> again.</description></item>
///   <item><description>For random access (scrubber, step buttons) await <see cref="SeekAsync"/>.</description></item>
/// </list>
/// </para>
/// All members must be called from the same thread (the UI thread); continuations
/// resume on the captured synchronization context.
/// </summary>
public sealed class AnimationFrameReader : IDisposable
{
    private readonly IAnimationSession _session;
    private readonly byte[] _buffer;
    private Task<int>? _inFlight;
    private int? _pendingSeek;
    private bool _seeking;
    private bool _disposed;

    public AnimationFrameReader(IAnimationSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _buffer = GC.AllocateUninitializedArray<byte>(session.Width * session.Height * 4);
    }

    public int Width => _session.Width;
    public int Height => _session.Height;
    public int FrameCount => _session.FrameCount;

    /// <summary>
    /// BGRA pixels of the frame most recently returned by <see cref="TryTakeFrame"/>
    /// or <see cref="SeekAsync"/>. Valid until the next <see cref="PrefetchNext"/> / <see cref="SeekAsync"/> call.
    /// </summary>
    public byte[] FrameBuffer => _buffer;

    /// <summary>Starts decoding the next frame on a background thread (no-op if one is already in flight).</summary>
    public void PrefetchNext()
    {
        if (_disposed || _seeking || _inFlight is not null) return;
        _inFlight = Task.Run(() => _session.ReadNextFrame(_buffer));
    }

    /// <summary>
    /// Returns <c>true</c> and the frame index when the prefetched frame is ready
    /// in <see cref="FrameBuffer"/>. Rethrows decode errors.
    /// </summary>
    public bool TryTakeFrame(out int frameIndex)
    {
        frameIndex = -1;
        if (_disposed || _seeking || _inFlight is not { IsCompleted: true } task) return false;

        _inFlight = null;
        frameIndex = task.GetAwaiter().GetResult();
        return true;
    }

    /// <summary>
    /// Decodes <paramref name="frameIndex"/> into <see cref="FrameBuffer"/>.
    /// Rapid successive calls (e.g. dragging a slider) are coalesced: superseded
    /// calls return -1 and only the latest target is decoded and returned.
    /// </summary>
    /// <returns>The decoded frame index, or -1 if this call was superseded or the reader was disposed.</returns>
    public async Task<int> SeekAsync(int frameIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frameIndex, FrameCount);
        if (_disposed) return -1;

        _pendingSeek = frameIndex;
        if (_seeking) return -1;

        _seeking = true;
        try
        {
            // Let any in-flight prefetch finish; its result is discarded.
            if (_inFlight is { } prefetch)
            {
                try { await prefetch; } catch { /* superseded */ }
                _inFlight = null;
            }

            int shown = -1;
            while (!_disposed && _pendingSeek is int target)
            {
                _pendingSeek = null;
                _inFlight = Task.Run(() => { _session.SeekToFrame(target, _buffer); return target; });
                try
                {
                    shown = await _inFlight;
                }
                finally
                {
                    _inFlight = null;
                }
            }

            return _disposed ? -1 : shown;
        }
        finally
        {
            _seeking = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Never dispose the native decoder while a background decode is using it.
        if (_inFlight is { IsCompleted: false } running)
        {
            running.ContinueWith(_ => _session.Dispose(), TaskScheduler.Default);
        }
        else
        {
            _session.Dispose();
        }
        _inFlight = null;
    }
}
