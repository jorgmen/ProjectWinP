namespace WebPViewer.Core.Decoding;

/// <summary>
/// LRU cache for decoded frames to avoid redundant decoding.
/// Bounded both by entry count and by total bytes, so large (e.g. 4K) frames
/// cannot accumulate into hundreds of megabytes.
/// Thread-safe for concurrent access from UI and background threads.
/// </summary>
public sealed class FrameCache : IDisposable
{
    /// <summary>Default byte budget: 64 MB (about two 4K BGRA frames).</summary>
    public const long DefaultMaxBytes = 64L * 1024 * 1024;

    private readonly int _maxFrames;
    private readonly long _maxBytes;
    private readonly Dictionary<string, LinkedListNode<Entry>> _map = new();
    private readonly LinkedList<Entry> _lruOrder = new();
    private readonly object _lock = new();
    private long _currentBytes;
    private bool _disposed;

    private readonly record struct Entry(string Key, byte[] Data);

    /// <summary>
    /// Creates a new frame cache.
    /// </summary>
    /// <param name="maxFrames">Maximum number of frames to keep cached.</param>
    /// <param name="maxBytes">Maximum total size of cached pixel data in bytes.
    /// Frames larger than this are not cached at all.</param>
    public FrameCache(int maxFrames = 50, long maxBytes = DefaultMaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxFrames, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxBytes, 0);
        _maxFrames = maxFrames;
        _maxBytes = maxBytes;
    }

    /// <summary>Gets the number of frames currently cached.</summary>
    public int Count
    {
        get { lock (_lock) return _map.Count; }
    }

    /// <summary>Gets the total size in bytes of all cached frames.</summary>
    public long CurrentBytes
    {
        get { lock (_lock) return _currentBytes; }
    }

    /// <summary>
    /// Attempts to retrieve a cached frame.
    /// </summary>
    /// <param name="key">Cache key (e.g., "filePath:frameIndex").</param>
    /// <param name="frameData">The cached frame data, if found.</param>
    /// <returns>True if the frame was found in cache.</returns>
    public bool TryGet(string key, out byte[]? frameData)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lruOrder.Remove(node);
                _lruOrder.AddFirst(node);
                frameData = node.Value.Data;
                return true;
            }
        }

        frameData = null;
        return false;
    }

    /// <summary>
    /// Adds or updates a frame in the cache. Evicts least recently used
    /// frames while the cache is over its frame or byte limit.
    /// </summary>
    /// <param name="key">Cache key (e.g., "filePath:frameIndex").</param>
    /// <param name="frameData">Raw pixel data for the frame.</param>
    public void Set(string key, byte[] frameData)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(frameData);

        lock (_lock)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                RemoveNode(existing);
            }

            if (frameData.LongLength > _maxBytes)
            {
                return; // would evict everything else and still not fit
            }

            var node = _lruOrder.AddFirst(new Entry(key, frameData));
            _map[key] = node;
            _currentBytes += frameData.LongLength;

            while (_lruOrder.Count > _maxFrames || _currentBytes > _maxBytes)
            {
                RemoveNode(_lruOrder.Last!);
            }
        }
    }

    /// <summary>Clears all cached frames.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _map.Clear();
            _lruOrder.Clear();
            _currentBytes = 0;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clear();
    }

    private void RemoveNode(LinkedListNode<Entry> node)
    {
        _lruOrder.Remove(node);
        _map.Remove(node.Value.Key);
        _currentBytes -= node.Value.Data.LongLength;
    }
}
